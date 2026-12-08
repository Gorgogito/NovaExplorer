(function(){
  var needle="{{1}}", body="{{2}}";
  if(!window.fetch) return;
  /*COMMON*/
  var ps=props(A(needle,1)); body=A(body,2);
  var text=body==='emptyObj'?'{}':body==='emptyArr'?'[]':'';
  window.fetch=new Proxy(window.fetch,{apply:function(t,th,args){
    if(matchReq(ps,reqProps(args[0],args[1]))){
      return Promise.resolve(new Response(text,{status:200,statusText:'OK'}));
    }
    return Reflect.apply(t,th,args);
  }});
})();
