// aliases: noeval, no-eval
(function(){
  var needle="{{1}}";
  /*COMMON*/
  var all=needle==="{{1}}", m=mk(A(needle,1));
  window.eval=new Proxy(window.eval,{apply:function(t,th,a){
    if(all||(typeof a[0]==='string'&&m(a[0]))) return;
    return Reflect.apply(t,th,a);
  }});
})();
