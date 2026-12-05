using System.IO.Compression;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web;
using MongoDB.Bson;

namespace UniShare.Services
{
    public static class ChatAttachmentStorageService
    {
        private const int MaxFiles = 5;
        private const int MaxFileSize = 10 * 1024 * 1024;
        private const int MaxTotalSize = 25 * 1024 * 1024;

        private static readonly Dictionary<string, string> AllowedTypes =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { ".jpg", "image/jpeg" },
                { ".jpeg", "image/jpeg" },
                { ".png", "image/png" },
                { ".gif", "image/gif" },
                { ".webp", "image/webp" },

                { ".mp4", "video/mp4" },
                { ".webm", "video/webm" },

                { ".pdf", "application/pdf" },
                { ".doc", "application/msword" },
                { ".docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document" },
                { ".xls", "application/vnd.ms-excel" },
                { ".xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" },
                { ".ppt", "application/vnd.ms-powerpoint" },
                { ".pptx", "application/vnd.openxmlformats-officedocument.presentationml.presentation" },
                { ".txt", "text/plain" }
            };

        private static string StoragePath
        {
            get
            {
                return HttpContext.Current.Server.MapPath(
                    "~/App_Data/ChatAttachments");
            }
        }

        public static List<BsonDocument> Save(
            IEnumerable<HttpPostedFileBase> uploadedFiles)
        {
            var files = (uploadedFiles ?? Enumerable.Empty<HttpPostedFileBase>())
                .Where(f => f != null && f.ContentLength > 0)
                .ToList();

            if (files.Count > MaxFiles)
                throw new InvalidOperationException(
                    "You can attach up to 5 files per message.");

            long totalSize = files.Sum(f => (long)f.ContentLength);

            if (totalSize > MaxTotalSize)
                throw new InvalidOperationException(
                    "The combined attachment size cannot exceed 25 MB.");

            foreach (var file in files)
            {
                if (file.ContentLength > MaxFileSize)
                    throw new InvalidOperationException(
                        "Each attachment must be 10 MB or smaller.");

                string extension = Path.GetExtension(file.FileName);

                if (string.IsNullOrWhiteSpace(extension) ||
                    !AllowedTypes.ContainsKey(extension))
                {
                    throw new InvalidOperationException(
                        "One or more files have an unsupported file type.");
                }

                if (!HasValidFileContent(file, extension.ToLowerInvariant()))
                {
                    throw new InvalidOperationException(
                        "One or more attachments do not match their file types. Please select valid files.");
                }
            }

            Directory.CreateDirectory(StoragePath);

            var savedAttachments = new List<BsonDocument>();

            try
            {
                foreach (var file in files)
                {
                    string originalName = Path.GetFileName(file.FileName);
                    string extension = Path.GetExtension(originalName).ToLowerInvariant();
                    string storedName = Guid.NewGuid().ToString("N") + extension;

                    string type = extension == ".jpg" ||
                                  extension == ".jpeg" ||
                                  extension == ".png" ||
                                  extension == ".gif" ||
                                  extension == ".webp"
                        ? "image"
                        : extension == ".mp4" || extension == ".webm"
                            ? "video"
                            : "file";

                    string fullPath = Path.Combine(StoragePath, storedName);

                    file.SaveAs(fullPath);

                    savedAttachments.Add(new BsonDocument
                    {
                        { "id", ObjectId.GenerateNewId() },
                        { "fileName", originalName },
                        { "storedName", storedName },
                        { "contentType", AllowedTypes[extension] },
                        { "type", type },
                        { "size", file.ContentLength }
                    });
                }

                return savedAttachments;
            }
            catch
            {
                Delete(savedAttachments);
                throw;
            }
        }

        public static void Delete(IEnumerable<BsonDocument> attachments)
        {
            if (attachments == null) return;

            foreach (var attachment in attachments)
            {
                string storedName = attachment.GetValue(
                    "storedName", "").AsString;

                string path;

                if (TryGetPath(storedName, out path) && File.Exists(path))
                    File.Delete(path);
            }
        }

        public static bool TryGetPath(string storedName, out string path)
        {
            path = null;

            if (string.IsNullOrWhiteSpace(storedName) ||
                storedName != Path.GetFileName(storedName))
                return false;

            string extension = Path.GetExtension(storedName);

            if (!AllowedTypes.ContainsKey(extension))
                return false;

            string nameWithoutExtension =
                Path.GetFileNameWithoutExtension(storedName);

            Guid parsed;

            if (!Guid.TryParseExact(nameWithoutExtension, "N", out parsed))
                return false;

            path = Path.Combine(StoragePath, storedName);
            return true;
        }

    
private static bool HasValidFileContent(
    HttpPostedFileBase file,
    string extension)
    {
            if (file == null || file.InputStream == null)
                return false;

            Stream stream = file.InputStream;

            if (!stream.CanSeek)
                return false;

            long originalPosition = stream.Position;

            try
            {
                stream.Position = 0;

                byte[] data;

                using (var memory = new MemoryStream())
                {
                    stream.CopyTo(memory);
                    data = memory.ToArray();
                }

                if (data.Length == 0)
                    return false;

                // JPEG
                if (extension == ".jpg" || extension == ".jpeg")
                {
                    return data.Length >= 3 &&
                           data[0] == 0xFF &&
                           data[1] == 0xD8 &&
                           data[2] == 0xFF;
                }

                // PNG
                if (extension == ".png")
                {
                    return data.Length >= 8 &&
                           data[0] == 0x89 &&
                           data[1] == 0x50 &&
                           data[2] == 0x4E &&
                           data[3] == 0x47 &&
                           data[4] == 0x0D &&
                           data[5] == 0x0A &&
                           data[6] == 0x1A &&
                           data[7] == 0x0A;
                }

                // GIF
                if (extension == ".gif")
                {
                    string signature = System.Text.Encoding.ASCII.GetString(
                        data, 0, Math.Min(6, data.Length));

                    return signature == "GIF87a" || signature == "GIF89a";
                }

                // WebP
                if (extension == ".webp")
                {
                    return data.Length >= 12 &&
                           System.Text.Encoding.ASCII.GetString(data, 0, 4) == "RIFF" &&
                           System.Text.Encoding.ASCII.GetString(data, 8, 4) == "WEBP";
                }

                // MP4
                if (extension == ".mp4")
                {
                    return data.Length >= 12 &&
                           System.Text.Encoding.ASCII.GetString(data, 4, 4) == "ftyp";
                }

                // WebM
                if (extension == ".webm")
                {
                    return data.Length >= 4 &&
                           data[0] == 0x1A &&
                           data[1] == 0x45 &&
                           data[2] == 0xDF &&
                           data[3] == 0xA3;
                }

                // PDF
                if (extension == ".pdf")
                {
                    return data.Length >= 5 &&
                           System.Text.Encoding.ASCII.GetString(data, 0, 5) == "%PDF-";
                }

                // Legacy Microsoft Office files
                if (extension == ".doc" ||
                    extension == ".xls" ||
                    extension == ".ppt")
                {
                    byte[] signature =
                    {
                0xD0, 0xCF, 0x11, 0xE0,
                0xA1, 0xB1, 0x1A, 0xE1
            };

                    return data.Length >= signature.Length &&
                           signature.SequenceEqual(data.Take(signature.Length));
                }

                // Modern Microsoft Office files
                if (extension == ".docx" ||
                    extension == ".xlsx" ||
                    extension == ".pptx")
                {
                    using (var memory = new MemoryStream(data))
                    using (var archive = new ZipArchive(
                        memory, ZipArchiveMode.Read))
                    {
                        bool hasContentTypes = archive.GetEntry(
                            "[Content_Types].xml") != null;

                        if (!hasContentTypes)
                            return false;

                        if (extension == ".docx")
                            return archive.GetEntry("word/document.xml") != null;

                        if (extension == ".xlsx")
                            return archive.GetEntry("xl/workbook.xml") != null;

                        return archive.GetEntry("ppt/presentation.xml") != null;
                    }
                }

                // Plain text: reject binary data and null bytes.
                if (extension == ".txt")
                {
                    return !data.Any(b => b == 0);
                }

                return false;
            }
            catch (InvalidDataException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
            finally
            {
                stream.Position = originalPosition;
            }
        }

    }

}
