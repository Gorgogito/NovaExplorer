(function(){
  var prune="{{1}}", need="{{2}}", pm="{{3}}";
  if(!prune||prune==="{{1}}"||!window.fetch) return;
  /*COMMON*/
  var run=mkPruner(prune,A(need,2)), ps=props(A(pm,3));
  window.fetch=new Proxy(window.fetch,{apply:function(t,th,args){
    var p=Reflect.apply(t,th,args);
    if(!matchReq(ps,reqProps(args[0],args[1]))) return p;
    return p.then(function(r){
      return r.clone().text().then(function(txt){
        var o; try{o=JSON.parse(txt);}catch(e){return r;}
        if(!run(o)) return r;
        var nr=new Response(JSON.stringify(o),{status:r.status,statusText:r.statusText,headers:r.headers});
        try{Object.defineProperty(nr,'url',{value:r.url});}catch(e){}
        return nr;
      },function(){return r;});
    });
  }});
})();
