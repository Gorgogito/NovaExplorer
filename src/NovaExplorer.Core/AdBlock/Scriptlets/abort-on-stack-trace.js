// aliases: aost
(function(){
  var chain="{{1}}", needle="{{2}}";
  if(!chain||chain==="{{1}}") return;
  /*COMMON*/
  needle=A(needle,2);
  var m=mk(needle), token=Math.random().toString(36).slice(2);
  walk(window,chain.split('.'),function(o,p,cur){
    var val=cur;
    try{Object.defineProperty(o,p,{configurable:true,
      get:function(){if(stackHas(m))throw new ReferenceError(token);return val;},
      set:function(v){if(stackHas(m))throw new ReferenceError(token);val=v;}});}catch(e){}
  });
  var prev=window.onerror;
  window.onerror=function(msg){if(typeof msg==='string'&&msg.indexOf(token)!==-1)return true;return prev?prev.apply(this,arguments):false;};
})();
