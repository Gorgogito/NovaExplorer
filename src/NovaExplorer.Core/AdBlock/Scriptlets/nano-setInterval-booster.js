// aliases: nano-sib, nano-setInterval-booster
(function(){
  var needle="{{1}}", delay="{{2}}", boost="{{3}}";
  /*COMMON*/
  var m=mk(A(needle,1)), d=A(delay,2), dn=d==='*'?null:(d===''?1000:parseInt(d,10)), b=parseFloat(A(boost,3))||0.05;
  if(!(b>=0.001&&b<=50)) return;
  window.setInterval=new Proxy(window.setInterval,{apply:function(t,th,a){
    var cb=a[0], ms=parseInt(a[1],10)||0;
    if((typeof cb==='function'||typeof cb==='string')&&(dn===null||dn===ms)&&m(String(cb))) a[1]=Math.max(1,Math.round(ms*b));
    return Reflect.apply(t,th,a);
  }});
})();
