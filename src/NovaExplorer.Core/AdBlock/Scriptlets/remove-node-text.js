// aliases: rmnt
(function(){
  var node="{{1}}", inc="{{2}}";
  if(!node||node==="{{1}}") return;
  /*COMMON*/
  var names=node.toLowerCase().split('|'), m=mk(A(inc,2));
  function handle(n){
    if(!n||n.nodeType===undefined) return;
    var nm=n.nodeName.toLowerCase();
    if(nm==='#text'){ var pn=n.parentNode&&n.parentNode.nodeName.toLowerCase(); if(names.indexOf('#text')<0&&names.indexOf(pn)<0) return; if(m(n.textContent)) n.textContent=''; return; }
    if(names.indexOf(nm)<0) return;
    if(m(n.textContent)) n.textContent='';
  }
  function scan(root){try{(root.querySelectorAll?root.querySelectorAll(names.join(',')):[]).forEach(handle);}catch(e){}}
  new MutationObserver(function(ms){ms.forEach(function(x){x.addedNodes.forEach(function(n){handle(n);if(n.querySelectorAll)scan(n);});});}).observe(document,{childList:true,subtree:true});
  scan(document);
})();
