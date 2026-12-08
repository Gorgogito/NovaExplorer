// aliases: rpnt, trusted-replace-node-text, trusted-rpnt
(function(){
  var node="{{1}}", pat="{{2}}", rep="{{3}}", o1="{{4}}", o2="{{5}}", o3="{{6}}", o4="{{7}}";
  if(!node||node==="{{1}}") return;
  /*COMMON*/
  var names=node.toLowerCase().split('|'), re=rx(A(pat,2)||'/^[\\s\\S]*$/',true); if(!re) return;
  rep=A(rep,3); var cond=null, opts=[A(o1,4),A(o2,5),A(o3,6),A(o4,7)];
  for(var i=0;i+1<opts.length;i+=2){ if(opts[i]==='condition') cond=mk(opts[i+1]); }
  function handle(n){
    if(!n||n.nodeType===undefined) return;
    var nm=n.nodeName.toLowerCase();
    if(names.indexOf(nm)<0) return;
    var t=n.textContent; if(cond&&!cond(t)) return;
    re.lastIndex=0; var out=t.replace(re,rep);
    if(out!==t) n.textContent=out;
  }
  function scan(root){try{if(root.querySelectorAll)root.querySelectorAll(names.join(',')).forEach(handle);}catch(e){}}
  new MutationObserver(function(ms){ms.forEach(function(x){x.addedNodes.forEach(function(n){handle(n);scan(n);});});}).observe(document,{childList:true,subtree:true});
  scan(document);
})();
