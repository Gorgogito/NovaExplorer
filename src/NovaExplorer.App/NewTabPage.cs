using System.Net;
using System.Text;
using NovaExplorer.Core.Models;

namespace NovaExplorer.App;

/// <summary>Genera el HTML de la página de nueva pestaña (Speed Dial).</summary>
public static class NewTabPage
{
    public static string Build(IEnumerable<SpeedDialItem> items, Theme theme, string? wallpaper, string token)
    {
        var dark = theme.Dark;
        var accent = theme.Accent;
        var text = theme.Text; var sub = theme.SubText;
        var wall = !string.IsNullOrEmpty(wallpaper);
        // Sobre una imagen de fondo las tarjetas son translúcidas para que se lea el texto.
        var bg = wall ? $"#000 url('{wallpaper}') center/cover fixed no-repeat" : theme.PageBg;
        var card = wall ? (dark ? "rgba(20,20,24,.62)" : "rgba(255,255,255,.72)") : theme.Surface;
        var hover = wall ? (dark ? "rgba(40,40,48,.78)" : "rgba(255,255,255,.9)") : theme.TabActive;
        var bgSolid = theme.Bg;
        var shadow = wall ? (dark ? "text-shadow:0 1px 8px rgba(0,0,0,.7)" : "text-shadow:0 1px 8px rgba(255,255,255,.7)") : "";
        var blur = wall ? "backdrop-filter:blur(10px)" : "";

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
                  {(FaviconStore.DataUri(i.Url) is { } ico ? $"<div class=\"icon site\"><img src=\"{ico}\" alt=\"\"></div>" : $"<div class=\"icon\">{letter}</div>")}
                  <div class="t">{title}</div><div class="h">{host}</div>
                </a>
                """);
        }

        return $$"""
            <!DOCTYPE html><html><head><meta charset="utf-8"><title>Nueva pestaña</title>
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; img-src data:; script-src 'unsafe-inline'">
            <style>
            *{box-sizing:border-box}body{margin:0;min-height:100vh;background:{{bg}};color:{{text}};font-family:'Segoe UI',sans-serif;
            display:flex;flex-direction:column;align-items:center;padding-top:12vh}
            h1{{{shadow}};font-weight:300;font-size:42px;margin:0 0 28px;letter-spacing:1px}h1 b{color:{{accent}};font-weight:600}
            form{width:min(560px,86vw);margin-bottom:46px}
            input{width:100%;padding:14px 22px;font-size:16px;border-radius:28px;border:1px solid transparent;outline:none;
            background:{{card}};color:{{text}};{{blur}}}input:focus{border-color:{{accent}}}
            .grid{display:grid;grid-template-columns:repeat(auto-fill,150px);gap:16px;justify-content:center;width:min(960px,92vw)}
            .tile{position:relative;background:{{card}};border-radius:14px;padding:18px 10px;text-align:center;text-decoration:none;
            color:{{text}};{{blur}};transition:background .15s,transform .15s}.tile:hover{background:{{hover}};transform:translateY(-2px)}
            .icon{width:52px;height:52px;border-radius:14px;background:{{accent}};color:#fff;font-size:24px;font-weight:600;
            display:flex;align-items:center;justify-content:center;margin:0 auto 10px}
            .icon.site{background:rgba(127,127,127,.16)}.icon.site img{width:32px;height:32px}
            .t{font-size:14px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}.h{font-size:11px;color:{{sub}};margin-top:2px;
            white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
            .rm{position:absolute;top:6px;right:6px;border:0;background:transparent;color:{{sub}};font-size:16px;cursor:pointer;
            opacity:0;border-radius:50%;width:22px;height:22px;line-height:20px}.tile:hover .rm{opacity:1}.rm:hover{background:{{bgSolid}}}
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
