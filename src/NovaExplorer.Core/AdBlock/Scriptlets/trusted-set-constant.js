// aliases: trusted-set
(function(){
  var chain="{{1}}", raw="{{2}}";
  if(!chain||chain==="{{1}}"||raw==="{{2}}") return;
  var value;
  try{value=JSON.parse(raw);}catch(e){return;}
  /*COMMON*/
  walk(window,chain.split('.'),function(o,p){
    try{Object.defineProperty(o,p,{configurable:true,enumerable:enumFor(o,p),get:function(){return value;},set:function(){}});}catch(e){}
  });
})();
