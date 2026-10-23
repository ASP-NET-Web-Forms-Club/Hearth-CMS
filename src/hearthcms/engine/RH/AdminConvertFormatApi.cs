using System;
using System.Web;
using System.engine.Markdown;

namespace System.engine.RH
{
    public static class AdminConvertFormatApi
    {
        public static void HandleRequest()
        {
            if (!AdminGuard.RequireLoginApi()) return;

            try
            {
                var req = HttpContext.Current.Request;
                string content = req.Form["content"] ?? "";
                string toFormat = (req.Form["to_format"] ?? "").Trim().ToLowerInvariant();

                string converted = "";
                if (toFormat == "markdown")
                {
                    // HTML -> Markdown
                    converted = HtmlToMarkdown.ToMarkdown(content);
                }
                else if (toFormat == "html")
                {
                    // Markdown -> HTML
                    converted = MarkdownToHtml.ToHtml(content);
                }
                else
                {
                    ApiHelper.WriteError("Invalid target format: " + toFormat);
                    return;
                }

                ApiHelper.WriteJson(new { success = true, content = converted });
            }
            catch (Exception ex)
            {
                ApiHelper.WriteError(ex.Message, 500);
            }
            ApiHelper.EndResponse();
        }
    }
}
