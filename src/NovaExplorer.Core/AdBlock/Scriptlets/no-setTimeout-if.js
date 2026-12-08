// aliases: nostif, setTimeout-defuser
(function(){
  var needle="{{1}}", delay="{{2}}";
  /*COMMON*/
  var m=mk(A(needle,1)), d=A(delay,2), dn=d===''||d==='*'?null:parseInt(d,10);
  window.setTimeout=new Proxy(window.setTimeout,{apply:function(t,th,a){
    var cb=a[0], ms=parseInt(a[1],10)||0;
    if((typeof cb==='function'||typeof cb==='string')&&m(String(cb))&&(dn===null||dn===ms)) a[0]=noop;
    return Reflect.apply(t,th,a);
  }});
})();
