using System;
using System.Configuration;
using System.IO;
using System.Web;
using System.Web.Mvc;
using Newtonsoft.Json.Linq;

namespace UniShare.Services
{
    public static class ReactAssetHelper
    {
        private const string EntryPoint = "src/main.jsx";

        public static IHtmlString Render(HtmlHelper html)
        {
#if DEBUG
            var devServer = (ConfigurationManager.AppSettings["ViteDevServer"] ?? "").Trim().TrimEnd('/');
            if (!String.IsNullOrWhiteSpace(devServer))
            {
                return new HtmlString(
                    "<script type=\"module\" src=\"" + HttpUtility.HtmlAttributeEncode(devServer + "/Scripts/react-app/@vite/client") + "\"></script>" +
                    "<script type=\"module\" src=\"" + HttpUtility.HtmlAttributeEncode(devServer + "/Scripts/react-app/" + EntryPoint) + "\"></script>");
            }
#endif
            return RenderProduction(html);
        }

        private static IHtmlString RenderProduction(HtmlHelper html)
        {
            var manifestPath = HttpContext.Current.Server.MapPath("~/Scripts/react-app/.vite/manifest.json");
            if (!File.Exists(manifestPath)) return new HtmlString(String.Empty);

            var manifest = JObject.Parse(File.ReadAllText(manifestPath));
            var entry = manifest[EntryPoint] as JObject;
            if (entry == null || String.IsNullOrWhiteSpace((string)entry["file"])) return new HtmlString(String.Empty);

            var tags = String.Empty;
            var css = entry["css"] as JArray;
            if (css != null)
            {
                foreach (var stylesheet in css)
                {
                    var url = new UrlHelper(html.ViewContext.RequestContext).Content("~/Scripts/react-app/" + (string)stylesheet);
                    tags += "<link rel=\"stylesheet\" href=\"" + HttpUtility.HtmlAttributeEncode(url) + "\" />";
                }
            }

            var scriptUrl = new UrlHelper(html.ViewContext.RequestContext).Content("~/Scripts/react-app/" + (string)entry["file"]);
            tags += "<script type=\"module\" src=\"" + HttpUtility.HtmlAttributeEncode(scriptUrl) + "\"></script>";
            return new HtmlString(tags);
        }
    }
}
