// aliases: aeld, prevent-addEventListener
(function(){
  var type="{{1}}", pat="{{2}}";
  /*COMMON*/
  var mt=mk(A(type,1)), mp=mk(A(pat,2));
  EventTarget.prototype.addEventListener=new Proxy(EventTarget.prototype.addEventListener,{apply:function(t,th,a){
    var fn=a[1], s;
    try{s=typeof fn==='function'?fn.toString():(fn&&typeof fn.handleEvent==='function'?fn.handleEvent.toString():String(fn));}catch(e){s='';}
    if(mt(String(a[0]))&&mp(s)) return;
    return Reflect.apply(t,th,a);
  }});
})();
