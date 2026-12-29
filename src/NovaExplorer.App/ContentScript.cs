namespace NovaExplorer.App;

/// <summary>
/// Script estático que se registra una vez por pestaña (antes de la primera navegación).
/// Al crearse cada documento pide a C# —por el objeto puente síncrono— los selectores a ocultar para esa URL.
/// El CSS se aplica con adoptedStyleSheets, que no depende de la CSP de la página.
/// </summary>
public static class ContentScript
{
    private const string Template = """
        (function(){
          var T=__TOKEN__;
          var wv=window.chrome&&window.chrome.webview;
          if(!wv||!wv.hostObjects||!wv.hostObjects.sync) return;
          var post=wv.postMessage.bind(wv);   // copia previa a los scripts de la página: no pueden interceptar el token
          var href=location.href;
          if(!/^https?:/i.test(href)) return;
          var isTop=window.top===window, raw;
          try{ raw=wv.hostObjects.sync.nova.Frame(href,isTop); }catch(e){ return; }
          if(!raw) return;
          var d; try{ d=JSON.parse(raw); }catch(e){ return; }

          function css(sels){
            if(!sels||!sels.length) return;
            var text=sels.map(function(s){return s+'{display:none!important}';}).join('\n');
            try{
              var sh=new CSSStyleSheet(); sh.replaceSync(text);
              document.adoptedStyleSheets=document.adoptedStyleSheets.concat([sh]); return;
            }catch(e){}
            var put=function(){var st=document.createElement('style');st.textContent=text;(document.head||document.documentElement).appendChild(st);};
            if(document.documentElement) put(); else document.addEventListener('DOMContentLoaded',put,{once:true});
          }
          css(d.hide);
          if(!isTop) return;

          wv.addEventListener('message',function(ev){
            var m=ev.data; if(m&&m.type==='nova-hide') css(m.selectors);
          });
          if(!d.generic) return;

          var seenC=new Set(),seenI=new Set(),qc=[],qi=[],timer=0;
          function flush(){
            timer=0; if(!qc.length&&!qi.length) return;
            post({type:'cosmetic',t:T,classes:qc.splice(0),ids:qi.splice(0)});
          }
          function scan(n,deep){
            if(!n||n.nodeType!==1) return;
            var list=[n];
            if(deep&&n.querySelectorAll){var all=n.querySelectorAll('[class],[id]');for(var i=0;i<all.length;i++)list.push(all[i]);}
            for(var k=0;k<list.length;k++){
              var el=list[k];
              if(el.id&&!seenI.has(el.id)&&seenI.size<20000){seenI.add(el.id);qi.push(el.id);}
              var cl=el.classList;
              if(cl) for(var j=0;j<cl.length;j++){var c=cl[j];if(!seenC.has(c)&&seenC.size<20000){seenC.add(c);qc.push(c);}}
            }
            if(!timer&&(qc.length||qi.length)) timer=setTimeout(flush,200);
          }
          function start(){
            scan(document.documentElement,true);
            new MutationObserver(function(recs){
              for(var i=0;i<recs.length;i++){
                var r=recs[i];
                if(r.type==='attributes') scan(r.target,false);
                else for(var j=0;j<r.addedNodes.length;j++) scan(r.addedNodes[j],true);
              }
            }).observe(document.documentElement,{childList:true,subtree:true,attributes:true,attributeFilter:['class','id']});
          }
          if(document.readyState==='loading') document.addEventListener('DOMContentLoaded',start,{once:true}); else start();
        })();
        """;

    public static string Bootstrap(string token) => Template.Replace("__TOKEN__", System.Text.Json.JsonSerializer.Serialize(token));
}
