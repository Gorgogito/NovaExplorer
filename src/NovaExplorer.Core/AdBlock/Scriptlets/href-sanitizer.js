(function(){
  var sel="{{1}}", src="{{2}}";
  if(!sel||sel==="{{1}}") return;
  /*COMMON*/
  src=A(src,2)||'text';
  function pick(a){
    if(src==='text') return a.textContent.trim();
    if(src.charAt(0)==='?'){try{return new URL(a.href).searchParams.get(src.slice(1))||'';}catch(e){return '';}}
    if(src.charAt(0)==='['&&src.slice(-1)===']') return a.getAttribute(src.slice(1,-1))||'';
    return '';
  }
  function run(){
    try{document.querySelectorAll(sel).forEach(function(a){
      var v=pick(a); if(!/^https?:\/\//i.test(v)) return;
      if(a.href!==v) a.setAttribute('href',v);
    });}catch(e){}
  }
  new MutationObserver(run).observe(document,{childList:true,subtree:true});
  if(document.readyState==='loading') document.addEventListener('DOMContentLoaded',run); else run();
})();
