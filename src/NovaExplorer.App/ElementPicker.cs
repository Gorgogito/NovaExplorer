using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace NovaExplorer.App;

/// <summary>
/// Selector visual para ocultar un elemento de la página. Corre en un mundo de JavaScript aislado: comparte el documento con la
/// página, pero no sus variables, así que esta no puede alterarlo. Solo atiende clics y teclas reales del usuario.
/// </summary>
internal static class ElementPicker
{
    /// <summary>Devuelve el selector CSS elegido, o null si se canceló o la página cambió mientras tanto.</summary>
    public static async Task<string?> PickAsync(CoreWebView2 core)
    {
        try
        {
            using var tree = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.getFrameTree", "{}"));
            var frameId = tree.RootElement.GetProperty("frameTree").GetProperty("frame").GetProperty("id").GetString();
            using var world = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.createIsolatedWorld", JsonSerializer.Serialize(new { frameId, worldName = "nova-picker" })));
            var contextId = world.RootElement.GetProperty("executionContextId").GetInt32();
            var json = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new { expression = Script, contextId, awaitPromise = true, returnByValue = true }));
            using var result = JsonDocument.Parse(json);
            if (result.RootElement.TryGetProperty("exceptionDetails", out var error)) Diag.Error("selector de elementos: " + error);
            return result.RootElement.GetProperty("result").TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }
        // Al navegar o cerrar la pestaña el mundo desaparece y la llamada termina con error: equivale a cancelar.
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException or KeyNotFoundException or ObjectDisposedException)
        {
            Diag.Log("picker: " + ex.Message);
            return null;
        }
    }

    // Todo se crea con el DOM y estilos CSSOM (sin innerHTML ni <style>), que funcionan con cualquier política de seguridad de la página.
    private const string Script = """
        new Promise(function(resolve){
          if(globalThis.__cancel) globalThis.__cancel();
          var host=document.createElement('div'), root=host.attachShadow({mode:'closed'});
          function mk(tag,css,text){var e=document.createElement(tag);e.style.cssText=css;if(text)e.textContent=text;return e;}
          var FONT="font:13px 'Segoe UI',sans-serif;color:#ececf1;";
          host.style.cssText='all:initial!important;position:fixed!important;inset:0!important;width:auto!important;height:auto!important;margin:0!important;padding:0!important;border:0!important;background:transparent!important;z-index:2147483647!important;display:block!important';
          var shield=mk('div','position:absolute;inset:0;cursor:crosshair'),
              boxes=mk('div','position:absolute;inset:0;pointer-events:none;overflow:hidden'),
              bar=mk('div',FONT+'position:absolute;left:50%;bottom:20px;transform:translateX(-50%);max-width:94vw;box-sizing:border-box;padding:12px 14px;border-radius:12px;background:#26272d;border:1px solid #4a4c58;box-shadow:0 6px 30px rgba(0,0,0,.5);text-align:center'),
              info=mk('div',FONT+'margin-bottom:10px'), row=mk('div','display:flex;gap:8px;justify-content:center;flex-wrap:wrap');
          bar.append(info,row); root.append(shield,boxes,bar);
          function button(text,main,act){
            var b=mk('button',FONT+'padding:6px 14px;border-radius:8px;cursor:pointer;border:1px solid #4a4c58;background:'+(main?'#7c6cff':'#1b1c20'),text);
            b.addEventListener('click',function(e){if(e.isTrusted) act();}); row.append(b); return b;
          }
          var chain=[],idx=0,similar=false,chosen=false;
          var bHide=button('Ocultar',true,function(){
                var sel=current(); if(!sel) return;
                all(sel).forEach(function(e){e.style.setProperty('display','none','important');}); done(sel);
              }),
              bUp=button('Más grande',false,function(){if(idx<chain.length-1)idx++;similar=false;paint();}),
              bDown=button('Más pequeño',false,function(){if(idx>0)idx--;similar=false;paint();}),
              bSim=button('',false,function(){similar=!similar;paint();}),
              bAgain=button('Elegir otro',false,function(){chosen=false;chain=[];paint();});
          button('Cancelar',false,function(){done(null);});

          function all(sel){try{return Array.from(document.querySelectorAll(sel)).filter(function(e){return e!==host;});}catch(e){return [];}}
          // Nombres con pinta de generados al azar: cambiarían en la próxima visita.
          function stable(n){return n.length<40&&/^[a-z_-][\w-]*$/i.test(n)&&!/\d{3,}|^(css|sc|jsx|svelte)-|[a-z]\d+[a-z]+\d|\d[a-z]\d/i.test(n);}
          function base(e){
            var s=CSS.escape(e.localName), src=e.localName==='iframe'?e.getAttribute('src'):null, m=src&&/^(https?:)?\/\/[^\/?#"\\]+/.exec(src);
            if(m) return s+'[src^="'+m[0]+'"]';
            return s+Array.from(e.classList).filter(stable).slice(0,3).map(function(c){return '.'+CSS.escape(c);}).join('');
          }
          function byId(e){if(!e.id||!stable(e.id)) return null;var s='#'+CSS.escape(e.id);return all(s).length===1?s:null;}
          function exact(e){
            var id=byId(e); if(id) return id;
            if(base(e)!==e.localName&&all(base(e)).length===1) return base(e);
            var parts=[];
            for(var n=e;n&&n!==document.documentElement;n=n.parentElement){
              var p=byId(n); if(p){parts.unshift(p);break;}
              p=base(n);
              var twins=n.parentElement?Array.from(n.parentElement.children).filter(function(x){return x.localName===n.localName&&x!==host;}):[];
              if(twins.length>1) p+=':nth-of-type('+(twins.indexOf(n)+1)+')';
              parts.unshift(p);
              // Solo se corta en algo con nombre: «div:nth-of-type(3)» a secas ocultaría cosas en otras páginas del sitio.
              if(base(n)!==n.localName&&all(parts.join(' > ')).length===1) break;
            }
            return parts.join(' > ');
          }
          function like(e){var s=base(e);return s!==e.localName&&all(s).length>1?s:null;}
          function current(){var e=chain[idx];return e?(similar&&like(e))||exact(e):null;}
          function paint(){
            boxes.textContent='';
            var sel=current(), hit=sel?all(sel):[];
            hit.slice(0,200).forEach(function(e){
              var r=e.getBoundingClientRect();
              boxes.append(mk('div','position:absolute;box-sizing:border-box;border:2px solid #7c6cff;background:rgba(124,108,255,.28);left:'+r.left+'px;top:'+r.top+'px;width:'+r.width+'px;height:'+r.height+'px'));
            });
            [bHide,bUp,bDown,bAgain].forEach(function(b){b.style.display=chosen?'':'none';});
            var s=chosen&&chain[idx]&&like(chain[idx]);
            bSim.style.display=s?'':'none';
            if(s) bSim.textContent=similar?'Solo este':'Los '+all(s).length+' parecidos';
            bUp.style.opacity=idx<chain.length-1?1:.4; bDown.style.opacity=idx>0?1:.4;
            info.textContent=!chosen?'Haz clic en lo que quieras ocultar (Esc para cancelar)':hit.length===1?'Se ocultará 1 elemento en este sitio':'Se ocultarán '+hit.length+' elementos en este sitio';
          }
          function under(x,y){
            var e=document.elementsFromPoint(x,y).filter(function(n){return n!==host&&n!==document.documentElement&&n!==document.body;})[0], r=[];
            for(;e&&e!==document.body&&e!==document.documentElement;e=e.parentElement) r.push(e);
            return r;
          }
          shield.addEventListener('mousemove',function(e){if(chosen||!e.isTrusted) return;chain=under(e.clientX,e.clientY);idx=0;paint();});
          shield.addEventListener('click',function(e){
            if(!e.isTrusted) return;
            var c=under(e.clientX,e.clientY); if(!c.length) return;
            chain=c;idx=0;similar=false;chosen=true;paint();
          });
          function key(e){if(e.key!=='Escape'||!e.isTrusted) return;e.preventDefault();e.stopImmediatePropagation();done(null);}
          function done(v){
            globalThis.__cancel=null;
            window.removeEventListener('keydown',key,true);window.removeEventListener('scroll',paint,true);window.removeEventListener('resize',paint);
            host.remove();resolve(v);
          }
          globalThis.__cancel=function(){done(null);};
          window.addEventListener('keydown',key,true);window.addEventListener('scroll',paint,true);window.addEventListener('resize',paint);
          // Un diálogo modal abierto deja inerte todo lo que esté fuera de él.
          var modal=Array.from(document.querySelectorAll('dialog:modal')).pop();
          (modal||document.documentElement).append(host);
          try{host.popover='manual';host.showPopover();}catch(e){}
          paint();
        })
        """;
}
