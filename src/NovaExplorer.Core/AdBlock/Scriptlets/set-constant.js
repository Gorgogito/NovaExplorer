// aliases: set
(function(){
  var chain="{{1}}", raw="{{2}}";
  if(!chain||chain==="{{1}}"||raw==="{{2}}") return;
  var fixed={'undefined':undefined,'false':false,'true':true,'null':null,'emptyStr':'','emptyArr':[],'emptyObj':{},
    'noopFunc':function(){},'trueFunc':function(){return true;},'falseFunc':function(){return false;},
    'noopCallbackFunc':function(){return function(){};},'throwFunc':function(){throw new Error('');},'-1':-1,'0':0,'1':1};
  var value;
  if(Object.prototype.hasOwnProperty.call(fixed,raw)) value=fixed[raw];
  else if(raw===''){value='';}
  else if(/^-?\d+(\.\d+)?$/.test(raw)){value=parseFloat(raw); if(!(Math.abs(value)<=32767)) return;}
  else return;
  /*COMMON*/
  walk(window,chain.split('.'),function(o,p){
    try{Object.defineProperty(o,p,{configurable:true,enumerable:enumFor(o,p),get:function(){return value;},set:function(){}});}catch(e){}
  });
})();
