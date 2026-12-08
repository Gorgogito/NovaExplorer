// aliases: aopw
(function(){
  var chain="{{1}}"; if(!chain||chain==="{{1}}") return;
  /*COMMON*/
  var token=Math.random().toString(36).slice(2);
  walk(window,chain.split('.'),function(o,p,cur){
    var val=cur;
    try{Object.defineProperty(o,p,{configurable:true,get:function(){return val;},set:function(){throw new ReferenceError(token);}});}catch(e){}
  });
  var prev=window.onerror;
  window.onerror=function(m){if(typeof m==='string'&&m.indexOf(token)!==-1)return true;return prev?prev.apply(this,arguments):false;};
})();
