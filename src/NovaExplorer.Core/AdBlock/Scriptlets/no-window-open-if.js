// aliases: nowoif, window.open-defuser
(function(){
  var pat="{{1}}", delay="{{2}}", hide="{{3}}", decoy="{{4}}";
  /*COMMON*/
  var m=mk(A(pat,1)); decoy=A(decoy,4);
  var dummy=function(){return {closed:false,focus:noop,blur:noop,close:noop,postMessage:noop,location:{href:'',assign:noop,replace:noop},document:{write:noop,writeln:noop,open:noop,close:noop}};};
  window.open=new Proxy(window.open,{apply:function(t,th,args){
    var url=args.length?String(args[0]):'';
    if(m(url)) return decoy==='obj'||decoy==='blank'?dummy():null;
    return Reflect.apply(t,th,args);
  }});
})();
