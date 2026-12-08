(function(){
  var pat="{{1}}", rep="{{2}}", pm="{{3}}", X=window.XMLHttpRequest;
  if(!pat||pat==="{{1}}"||!X) return;
  /*COMMON*/
  var re=rx(pat,false); if(!re) return;
  rep=A(rep,2); var ps=props(A(pm,3));
  var open=X.prototype.open;
  X.prototype.open=function(m,u){this.__nvq={method:String(m).toUpperCase(),url:absUrl(u)};return open.apply(this,arguments);};
  ['response','responseText'].forEach(function(name){
    var d=Object.getOwnPropertyDescriptor(X.prototype,name); if(!d||!d.get) return;
    Object.defineProperty(X.prototype,name,{configurable:true,enumerable:d.enumerable,get:function(){
      var v=d.get.call(this);
      if(this.readyState!==4||typeof v!=='string'||!this.__nvq||!matchReq(ps,this.__nvq)) return v;
      if(this.__nvS!==v){this.__nvS=v;re.lastIndex=0;this.__nvO=v.replace(re,rep);}
      return this.__nvO;
    }});
  });
})();
