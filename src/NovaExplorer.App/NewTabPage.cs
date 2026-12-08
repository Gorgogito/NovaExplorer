using System.Net;
using System.Text;
using NovaExplorer.Core.Models;

namespace NovaExplorer.App;

/// <summary>Genera el HTML de la página de nueva pestaña (Speed Dial).</summary>
public static class NewTabPage
{
    public static string Build(IEnumerable<SpeedDialItem> items, bool dark, string token)
    {
        var bg = dark ? "#1B1C20" : "#E9EAEE";
        var card = dark ? "#26272D" : "#FFFFFF";
        var hover = dark ? "#33353D" : "#F0F0F5";
        var text = dark ? "#ECECF1" : "#1D1E23";
        var sub = dark ? "#9A9CA8" : "#6B6D78";
        var accent = dark ? "#7C6CFF" : "#5B49E8";

        var sb = new StringBuilder();
        foreach (var i in items)
        {
            var url = WebUtility.HtmlEncode(i.Url);
            var title = WebUtility.HtmlEncode(i.Title);
            var letter = WebUtility.HtmlEncode(string.IsNullOrEmpty(i.Title) ? "?" : i.Title[..1].ToUpperInvariant());
            var host = Uri.TryCreate(i.Url, UriKind.Absolute, out var u) ? WebUtility.HtmlEncode(u.Host) : "";
            sb.Append($"""
                <a class="tile" href="{url}" data-url="{url}">
                  <button class="rm" title="Quitar">&times;</button>
                  <div class="icon">{letter}</div>
                  <div class="t">{title}</div><div class="h">{host}</div>
                </a>
                """);
        }

        return $$"""
            <!DOCTYPE html><html><head><meta charset="utf-8"><title>Nueva pestaña</title>
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'">
            <style>
            *{box-sizing:border-box}body{margin:0;background:{{bg}};color:{{text}};font-family:'Segoe UI',sans-serif;
            display:flex;flex-direction:column;align-items:center;padding-top:12vh}
            h1{font-weight:300;font-size:42px;margin:0 0 28px;letter-spacing:1px}h1 b{color:{{accent}};font-weight:600}
            form{width:min(560px,86vw);margin-bottom:46px}
            input{width:100%;padding:14px 22px;font-size:16px;border-radius:28px;border:1px solid transparent;outline:none;
            background:{{card}};color:{{text}}}input:focus{border-color:{{accent}}}
            .grid{display:grid;grid-template-columns:repeat(auto-fill,150px);gap:16px;justify-content:center;width:min(960px,92vw)}
            .tile{position:relative;background:{{card}};border-radius:14px;padding:18px 10px;text-align:center;text-decoration:none;
            color:{{text}};transition:background .15s,transform .15s}.tile:hover{background:{{hover}};transform:translateY(-2px)}
            .icon{width:52px;height:52px;border-radius:14px;background:{{accent}};color:#fff;font-size:24px;font-weight:600;
            display:flex;align-items:center;justify-content:center;margin:0 auto 10px}
            .t{font-size:14px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}.h{font-size:11px;color:{{sub}};margin-top:2px;
            white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
            .rm{position:absolute;top:6px;right:6px;border:0;background:transparent;color:{{sub}};font-size:16px;cursor:pointer;
            opacity:0;border-radius:50%;width:22px;height:22px;line-height:20px}.tile:hover .rm{opacity:1}.rm:hover{background:{{bg}}}
            </style></head><body>
            <h1>Nova<b>Explorer</b></h1>
            <form id="f"><input id="q" autofocus autocomplete="off" placeholder="Buscar o escribir una dirección"></form>
            <div class="grid">{{sb}}</div>
            <script>
            document.getElementById('f').addEventListener('submit',function(e){e.preventDefault();
              var v=document.getElementById('q').value;if(v)window.chrome.webview.postMessage({type:'search',t:'{{token}}',q:v});});
            document.querySelectorAll('.rm').forEach(function(b){b.addEventListener('click',function(e){
              e.preventDefault();e.stopPropagation();
              window.chrome.webview.postMessage({type:'remove',t:'{{token}}',url:b.parentElement.dataset.url});
              b.parentElement.remove();});});
            </script></body></html>
            """;
    }
}
