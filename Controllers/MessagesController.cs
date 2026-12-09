using System;
using System.Web;
using System.Web.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using UniShare.Services;
using System.Collections.Generic;
using System.IO;
using System.Globalization;

namespace UniShare.Controllers
{
    [Authorize]
    [VerifiedStudent]
    public class MessagesController : Controller
    {
        [HttpGet]
        public ActionResult Index(string userId, string itemId, string conversationId, string bookingId = null)
        {
            ObjectId currentUserId;
            if (!ObjectId.TryParse(User.Identity.Name, out currentUserId)) return new HttpStatusCodeResult(401);
            ViewBag.InitialConversationId = conversationId ?? "";
            ViewBag.ChatNotice = "";
            if (!string.IsNullOrWhiteSpace(userId) || !string.IsNullOrWhiteSpace(itemId))
            {
                ObjectId ownerId, listingId;
                if (!ObjectId.TryParse(userId, out ownerId) || !ObjectId.TryParse(itemId, out listingId))
                    ViewBag.ChatNotice = "This item's conversation could not be opened.";
                else
                {
                    if (!string.IsNullOrWhiteSpace(bookingId))
                    {
                        ObjectId parsedBookingId;
                        var booking = ObjectId.TryParse(bookingId, out parsedBookingId)
                            ? BookingService.GetForParticipant(bookingId, currentUserId)
                            : null;

                        if (booking == null)
                        {
                            ViewBag.ChatNotice = "This rental conversation could not be opened.";
                        }
                        else
                        {
                            var bOwnerVal = booking.GetValue("ownerId", BsonNull.Value);
                            var bBorrowerVal = booking.GetValue("borrowerId", booking.GetValue("renterId", BsonNull.Value));
                            var bItemVal = booking.GetValue("itemId", BsonNull.Value);
                            ObjectId bOwnerId = bOwnerVal.IsObjectId ? bOwnerVal.AsObjectId : ObjectId.Empty;
                            ObjectId bBorrowerId = ObjectId.Empty;
                            if (bBorrowerVal.IsObjectId) bBorrowerId = bBorrowerVal.AsObjectId;
                            else if (bBorrowerVal.IsString) ObjectId.TryParse(bBorrowerVal.AsString, out bBorrowerId);
                            ObjectId bItemId = bItemVal.IsObjectId ? bItemVal.AsObjectId : ObjectId.Empty;

                            if (bOwnerId == ObjectId.Empty || bBorrowerId == ObjectId.Empty || bItemId == ObjectId.Empty)
                            {
                                ViewBag.ChatNotice = "This rental conversation could not be opened.";
                            }
                            else
                            {
                                var started = ChatroomService.StartOrFind(
                                    bBorrowerId, bOwnerId, bItemId, parsedBookingId);

                                if (started.HasValue)
                                    ViewBag.InitialConversationId = started.Value.ToString();
                                else
                                    ViewBag.ChatNotice = "You cannot start a conversation for this item.";
                            }
                        }
                    }
                    else
                    {
                        var started = ChatroomService.StartOrFind(currentUserId, ownerId, listingId);

                        if (started.HasValue) ViewBag.InitialConversationId = started.Value.ToString();
                        else ViewBag.ChatNotice = "You cannot start a conversation for this item.";
                    }
                }
            }
            return View("~/Views/Chatroom/Chatroom.cshtml");
        }

        [HttpGet]
        public ActionResult Conversations()
        {
            ObjectId userId;
            if (!ObjectId.TryParse(User.Identity.Name, out userId)) return Json(new { ok = false, message = "Please sign in again." }, JsonRequestBehavior.AllowGet);
            try { return Json(new { ok = true, conversations = ChatroomService.GetConversations(userId) }, JsonRequestBehavior.AllowGet); }
            catch (MongoException) { Response.StatusCode = 503; return Json(new { ok = false, message = "Messages are temporarily unavailable." }, JsonRequestBehavior.AllowGet); }
        }

        [HttpGet]
        public ActionResult Thread(string id)
        {
            ObjectId userId;
            if (!ObjectId.TryParse(User.Identity.Name, out userId)) return Json(new { ok = false, message = "Please sign in again." }, JsonRequestBehavior.AllowGet);
            try
            {
                var thread = ChatroomService.GetThread(userId, id);
                if (thread == null) { Response.StatusCode = 404; return Json(new { ok = false, message = "Conversation not found." }, JsonRequestBehavior.AllowGet); }
                return Json(new { ok = true, thread }, JsonRequestBehavior.AllowGet);
            }
            catch (MongoException) { Response.StatusCode = 503; return Json(new { ok = false, message = "This conversation could not be loaded." }, JsonRequestBehavior.AllowGet); }
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult Send(string id, string text)
        {
            ObjectId userId;
            if (!ObjectId.TryParse(User.Identity.Name, out userId)) return Json(new { ok = false, message = "Please sign in again." });
            text = (text ?? "").Trim();
            if (text.Length == 0 || text.Length > 500) return Json(new { ok = false, message = "Write a message up to 500 characters." });
            try
            {
                var message = ChatroomService.Send(userId, id, text);
                if (message == null) { Response.StatusCode = 404; return Json(new { ok = false, message = "Conversation not found." }); }
                return Json(new { ok = true, message });
            }
            catch (MongoException) { Response.StatusCode = 503; return Json(new { ok = false, message = "Your message could not be sent. Try again." }); }
        }


        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult Unsend(string id)
        {
            ObjectId userId;

            if (!ObjectId.TryParse(User.Identity.Name, out userId))
                return Json(new
                {
                    ok = false,
                    message = "Please sign in again."
                });

            try
            {
                var attachments = ChatroomService.UnsendMessage(userId, id);

                if (attachments == null)
                {
                    Response.StatusCode = 404;

                    return Json(new
                    {
                        ok = false,
                        message = "This message could not be unsent."
                    });
                }

                // The message has already been marked as unsent in MongoDB.
                // Now remove its physical attachment files.
                try
                {
                    ChatAttachmentStorageService.Delete(attachments);
                }
                catch (IOException)
                {
                    // The message remains unsent even if file cleanup fails.
                }
                catch (UnauthorizedAccessException)
                {
                    // The message remains unsent even if file cleanup fails.
                }

                return Json(new
                {
                    ok = true,
                    message = "This message was unsent."
                });
            }
            catch (MongoException)
            {
                Response.StatusCode = 503;

                return Json(new
                {
                    ok = false,
                    message = "The message could not be unsent. Please try again."
                });
            }
        }


        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult SendWithAttachments(string id, string text)
        {
            ObjectId userId;

            if (!ObjectId.TryParse(User.Identity.Name, out userId))
                return Json(new
                {
                    ok = false,
                    message = "Please sign in again."
                });

            text = (text ?? "").Trim();

            if (text.Length > 500)
                return Json(new
                {
                    ok = false,
                    message = "Your message cannot exceed 500 characters."
                });

            // Check conversation access before saving uploaded files.
            if (!ChatroomService.IsParticipant(userId, id))
            {
                Response.StatusCode = 404;

                return Json(new
                {
                    ok = false,
                    message = "Conversation not found."
                });
            }

            var uploadedFiles = Request.Files.GetMultiple("attachments");

            if (uploadedFiles == null || uploadedFiles.Count == 0)
                return Json(new
                {
                    ok = false,
                    message = "Please select at least one attachment."
                });

            List<BsonDocument> savedAttachments = null;
            bool messageSaved = false;

            try
            {
                savedAttachments = ChatAttachmentStorageService.Save(uploadedFiles);

                if (savedAttachments.Count == 0)
                    return Json(new
                    {
                        ok = false,
                        message = "Please select at least one attachment."
                    });

                var message = ChatroomService.SendWithAttachments(
                    userId,
                    id,
                    text,
                    savedAttachments);

                if (message == null)
                {
                    Response.StatusCode = 404;

                    return Json(new
                    {
                        ok = false,
                        message = "Conversation not found."
                    });
                }

                messageSaved = true;

                return Json(new
                {
                    ok = true,
                    message
                });
            }
            catch (InvalidOperationException ex)
            {
                return Json(new
                {
                    ok = false,
                    message = ex.Message
                });
            }
            catch (IOException)
            {
                Response.StatusCode = 500;

                return Json(new
                {
                    ok = false,
                    message = "An attachment could not be saved. Please try again."
                });
            }
            catch (MongoException)
            {
                Response.StatusCode = 503;

                return Json(new
                {
                    ok = false,
                    message = "Your message could not be saved. Please try again."
                });
            }
            finally
            {
                // Remove uploaded files if the message was not successfully saved.
                if (!messageSaved && savedAttachments != null)
                    ChatAttachmentStorageService.Delete(savedAttachments);
            }
        }


        [HttpGet]
        public ActionResult Attachment(string id, string attachmentId)
        {
            ObjectId userId;

            if (!ObjectId.TryParse(User.Identity.Name, out userId))
                return new HttpStatusCodeResult(401);

            try
            {
                var attachment = ChatroomService.GetAttachment(
                    userId, id, attachmentId);

                if (attachment == null)
                    return HttpNotFound();

                string storedName = attachment.GetValue(
                    "storedName", "").AsString;

                string path;

                if (!ChatAttachmentStorageService.TryGetPath(
                    storedName, out path))
                    return HttpNotFound();

                if (!System.IO.File.Exists(path))
                    return HttpNotFound();

                string fileName = Path.GetFileName(
                    attachment.GetValue("fileName", "attachment").AsString);

                string contentType = attachment.GetValue(
                    "contentType", "application/octet-stream").AsString;

                string type = attachment.GetValue(
                    "type", "file").AsString;

                // Images and videos can be previewed.
                // Other files will be downloaded.
                bool inline = type == "image" || type == "video";

                fileName = fileName
                    .Replace("\"", "")
                    .Replace("\r", "")
                    .Replace("\n", "");

                Response.AddHeader(
                    "Content-Disposition",
                    (inline ? "inline" : "attachment") +
                    "; filename=\"" + fileName + "\"");

                Response.AddHeader(
                    "X-Content-Type-Options", "nosniff");

                Response.Cache.SetCacheability(
                    HttpCacheability.Private);

                Response.Cache.SetNoStore();

                return StreamFileWithRanges(path, contentType);
            }
            catch (MongoException)
            {
                Response.StatusCode = 503;

                return Content(
                    "The attachment is temporarily unavailable.");
            }
        }


        private ActionResult StreamFileWithRanges(string path, string contentType)
        {
            using (FileStream fileStream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                long fileLength = fileStream.Length;
                string rangeHeader = Request.Headers["Range"];

                Response.BufferOutput = false;
                Response.ContentType = contentType;
                Response.AddHeader("Accept-Ranges", "bytes");

                if (!string.IsNullOrEmpty(rangeHeader))
                {
                    long start;
                    long end;

                    if (!TryGetByteRange(rangeHeader, fileLength, out start, out end))
                    {
                        Response.StatusCode = 416;
                        Response.TrySkipIisCustomErrors = true;
                        Response.AddHeader("Content-Range", "bytes */" + fileLength);
                        Response.AddHeader("Content-Length", "0");

                        return new EmptyResult();
                    }

                    long bytesToSend = end - start + 1;

                    Response.StatusCode = 206;
                    Response.AddHeader(
                        "Content-Range",
                        "bytes " + start + "-" + end + "/" + fileLength);

                    Response.AddHeader(
                        "Content-Length",
                        bytesToSend.ToString(CultureInfo.InvariantCulture));

                    fileStream.Position = start;

                    CopyFileToResponse(fileStream, bytesToSend);
                }
                else
                {
                    Response.StatusCode = 200;

                    Response.AddHeader(
                        "Content-Length",
                        fileLength.ToString(CultureInfo.InvariantCulture));

                    CopyFileToResponse(fileStream, fileLength);
                }
            }

            return new EmptyResult();
        }

        private bool TryGetByteRange(
            string rangeHeader,
            long fileLength,
            out long start,
            out long end)
        {
            start = 0;
            end = 0;

            if (fileLength <= 0 ||
                string.IsNullOrWhiteSpace(rangeHeader) ||
                !rangeHeader.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string range = rangeHeader.Substring(6).Trim();

            // This implementation supports one range per request.
            if (range.Contains(","))
                return false;

            string[] parts = range.Split('-');

            if (parts.Length != 2)
                return false;

            if (string.IsNullOrWhiteSpace(parts[0]))
            {
                long suffixLength;

                if (!long.TryParse(
                    parts[1], NumberStyles.None,
                    CultureInfo.InvariantCulture, out suffixLength) ||
                    suffixLength <= 0)
                {
                    return false;
                }

                start = Math.Max(0, fileLength - suffixLength);
                end = fileLength - 1;

                return true;
            }

            if (!long.TryParse(
                parts[0], NumberStyles.None,
                CultureInfo.InvariantCulture, out start))
            {
                return false;
            }

            if (start < 0 || start >= fileLength)
                return false;

            if (string.IsNullOrWhiteSpace(parts[1]))
            {
                end = fileLength - 1;
                return true;
            }

            if (!long.TryParse(
                parts[1], NumberStyles.None,
                CultureInfo.InvariantCulture, out end))
            {
                return false;
            }

            if (end < start)
                return false;

            end = Math.Min(end, fileLength - 1);

            return true;
        }

        private void CopyFileToResponse(Stream source, long bytesToCopy)
        {
            byte[] buffer = new byte[64 * 1024];
            long remaining = bytesToCopy;

            while (remaining > 0)
            {
                int bytesRead = source.Read(
                    buffer, 0,
                    (int)Math.Min(buffer.Length, remaining));

                if (bytesRead <= 0)
                    break;

                Response.OutputStream.Write(buffer, 0, bytesRead);
                remaining -= bytesRead;
            }
        }


    }
}
