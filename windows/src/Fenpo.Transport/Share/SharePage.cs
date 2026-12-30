using System.Globalization;
using System.Net;
using System.Text;

namespace Fenpo.Transport.Share;

/// <summary>
/// The page a device without Fenpo opens: the files to download and a button to send some back. Everything is in the page
/// itself, nothing comes from the internet.
/// </summary>
internal static class SharePage
{
    private const string _style = """
        :root{color-scheme:light dark;--b:#f6f4f7;--c:#fff;--t:#1b1f3b;--s:#6a6e86;--l:#e6e2ea;--a:#5b63d6}
        @media(prefers-color-scheme:dark){:root{--b:#15172a;--c:#1f2239;--t:#f2f1f7;--s:#a5a8bf;--l:#32365a;--a:#8f96f0}}
        *{box-sizing:border-box}body{margin:0;background:var(--b);color:var(--t);font:16px/1.45 system-ui,sans-serif}
        main{max-width:560px;margin:0 auto;padding:32px 18px 48px}h1{font-size:24px;margin:0 0 4px}h2{font-size:17px;margin:28px 0 10px}
        p{margin:0;color:var(--s)}ul{list-style:none;margin:18px 0 0;padding:0;background:var(--c);border:1px solid var(--l);border-radius:16px;overflow:hidden}
        ul:empty{display:none}li{display:flex;gap:12px;align-items:center;padding:12px 14px;border-top:1px solid var(--l)}li:first-child{border-top:0}
        li div{flex:1;min-width:0}b{display:block;font-weight:600;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}small{color:var(--s)}
        a,label{display:inline-block;background:var(--a);color:#fff;border-radius:12px;padding:10px 16px;font-weight:600;text-decoration:none;cursor:pointer}
        @media(prefers-color-scheme:dark){a,label{color:#15172a}}input{position:absolute;opacity:0;width:1px;height:1px}input:focus+span{outline:2px solid var(--t);outline-offset:14px;border-radius:2px}
        """;

    private const string _script = """
        const list=document.getElementById('up'),pick=document.getElementById('f');let chain=Promise.resolve();
        pick&&pick.addEventListener('change',()=>{for(const file of pick.files)add(file);pick.value=''});
        function add(file){const li=document.createElement('li'),d=document.createElement('div'),b=document.createElement('b'),s=document.createElement('small');
        b.textContent=file.name;d.append(b,s);li.append(d);list.append(li);chain=chain.then(()=>send(file,s))}
        function send(file,s){return new Promise(done=>{const r=new XMLHttpRequest();r.open('POST','up?name='+encodeURIComponent(file.name));
        r.upload.onprogress=e=>{if(e.total)s.textContent=T.sending.replace('{0}',Math.floor(e.loaded*100/e.total))};
        r.onload=()=>{s.textContent=r.status===200?T.sent:r.status===507?T.full:T.failed;done()};r.onerror=()=>{s.textContent=T.failed;done()};
        s.textContent=T.sending.replace('{0}',0);r.send(file)})}
        """;

    /// <summary>
    /// Writes the page.
    /// </summary>
    /// <param name="texts">What it says.</param>
    /// <param name="files">Names and sizes of the files offered, in order.</param>
    /// <param name="receives">Whether the other device may send files back.</param>
    /// <param name="nonce">Allows the page's own script and nothing else (Content-Security-Policy).</param>
    /// <returns>HTML.</returns>
    public static string Write(ShareTexts texts, IReadOnlyList<(string Name, long Size)> files, bool receives, string nonce)
    {
        var page = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"<!doctype html><html lang=\"{Text(texts.Language)}\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>{Text(texts.Title)}</title><style nonce=\"{nonce}\">{_style}</style></head><body><main>")
            .Append(CultureInfo.InvariantCulture, $"<h1>{Text(texts.Title)}</h1><p>{Text(files.Count > 0 ? texts.Lead : texts.Empty)}</p><ul>");

        for (var index = 0; index < files.Count; index++)
        {
            page.Append(CultureInfo.InvariantCulture, $"<li><div><b>{Text(files[index].Name)}</b><small>{Size(files[index].Size)}</small></div><a href=\"f/{index}\" download=\"{Text(files[index].Name)}\">{Text(texts.Download)}</a></li>");
        }

        page.Append("</ul>");

        if (receives)
        {
            page.Append(CultureInfo.InvariantCulture, $"<h2>{Text(texts.SendTitle)}</h2><label><input id=\"f\" type=\"file\" multiple><span>{Text(texts.Send)}</span></label><ul id=\"up\"></ul>")
                .Append(CultureInfo.InvariantCulture, $"<script nonce=\"{nonce}\">const T={{sending:{Script(texts.Sending)},sent:{Script(texts.Sent)},failed:{Script(texts.Failed)},full:{Script(texts.Full)}}};{_script}</script>");
        }

        return page.Append("</main></body></html>").ToString();
    }

    private static string Text(string value) => WebUtility.HtmlEncode(value);

    // As a JavaScript string; the serializer writes "<" as an escape, so a text cannot end the script.
    private static string Script(string value) => System.Text.Json.JsonSerializer.Serialize(value);

    private static string Size(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = (double)bytes;
        var unit = 0;

        for (; value >= 1024 && unit < units.Length - 1; unit++)
        {
            value /= 1024;
        }

        return string.Create(CultureInfo.CurrentUICulture, $"{Math.Round(value, unit < 2 ? 0 : 1)} {units[unit]}");
    }
}
