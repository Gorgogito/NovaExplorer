// aliases: acs, abort-current-inline-script, acis
(function(){
  var chain="{{1}}", needle="{{2}}";
  if(!chain||chain==="{{1}}") return;
  /*COMMON*/
  needle=A(needle,2);
  var token=Math.random().toString(36).slice(2), m=needle?mk(needle):null, self=document.currentScript;
  function culprit(){
    var cs=document.currentScript;
    if(!cs||cs===self) return false;
    if(!m) return true;
    return m(cs.src?cs.src:cs.textContent);
  }
  walk(window,chain.split('.'),function(o,p,cur){
    var val=cur;
    try{Object.defineProperty(o,p,{configurable:true,
      get:function(){if(culprit())throw new ReferenceError(token);return val;},
      set:function(v){if(culprit())throw new ReferenceError(token);val=v;}});}catch(e){}
  });
  var prev=window.onerror;
  window.onerror=function(msg){if(typeof msg==='string'&&msg.indexOf(token)!==-1)return true;return prev?prev.apply(this,arguments):false;};
})();
