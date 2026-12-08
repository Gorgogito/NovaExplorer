// aliases: rc
(function(){
  var cls="{{1}}", sel="{{2}}", opt="{{3}}";
  if(!cls||cls==="{{1}}") return;
  /*COMMON*/
  var cs=cls.split('|'), s=A(sel,2)||cs.map(function(c){return '.'+c;}).join(','), o=A(opt,3);
  function run(){try{document.querySelectorAll(s).forEach(function(e){cs.forEach(function(c){e.classList.remove(c);});});}catch(e){}}
  if(o.indexOf('asap')>=0) run();
  if(document.readyState==='loading') document.addEventListener('DOMContentLoaded',run); else run();
  if(o.indexOf('stay')>=0) new MutationObserver(run).observe(document,{childList:true,subtree:true,attributes:true});
})();
