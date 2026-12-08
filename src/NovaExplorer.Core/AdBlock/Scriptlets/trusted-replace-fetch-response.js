// aliases: trusted-rpfr
(function(){
  var pat="{{1}}", rep="{{2}}", pm="{{3}}";
  if(!pat||pat==="{{1}}"||!window.fetch) return;
  /*COMMON*/
  var re=rx(pat,false); if(!re) return;
  rep=A(rep,2); var ps=props(A(pm,3));
  window.fetch=new Proxy(window.fetch,{apply:function(t,th,args){
    var p=Reflect.apply(t,th,args);
    if(!matchReq(ps,reqProps(args[0],args[1]))) return p;
    return p.then(function(r){
      return r.clone().text().then(function(txt){
        re.lastIndex=0; var out=txt.replace(re,rep);
        if(out===txt) return r;
        var nr=new Response(out,{status:r.status,statusText:r.statusText,headers:r.headers});
        try{Object.defineProperty(nr,'url',{value:r.url});}catch(e){}
        return nr;
      },function(){return r;});
    });
  }});
})();
