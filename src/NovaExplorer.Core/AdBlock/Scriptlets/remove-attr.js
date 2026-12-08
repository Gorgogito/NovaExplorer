// aliases: ra
(function(){
  var attr="{{1}}", sel="{{2}}", opt="{{3}}";
  if(!attr||attr==="{{1}}") return;
  /*COMMON*/
  var attrs=attr.split('|'), s=A(sel,2)||attrs.map(function(a){return '['+a+']';}).join(','), o=A(opt,3);
  function run(){try{document.querySelectorAll(s).forEach(function(e){attrs.forEach(function(a){e.removeAttribute(a);});});}catch(e){}}
  if(o.indexOf('asap')>=0) run();
  if(document.readyState==='loading') document.addEventListener('DOMContentLoaded',run); else run();
  if(o.indexOf('stay')>=0) new MutationObserver(run).observe(document,{childList:true,subtree:true,attributes:true});
})();
