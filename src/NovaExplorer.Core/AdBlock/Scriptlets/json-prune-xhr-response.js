(function(){
  var prune="{{1}}", need="{{2}}", pm="{{3}}", X=window.XMLHttpRequest;
  if(!prune||prune==="{{1}}"||!X) return;
  /*COMMON*/
  var run=mkPruner(prune,A(need,2)), ps=props(A(pm,3));
  var open=X.prototype.open;
  X.prototype.open=function(m,u){this.__nvq={method:String(m).toUpperCase(),url:absUrl(u)};return open.apply(this,arguments);};
  ['response','responseText'].forEach(function(name){
    var d=Object.getOwnPropertyDescriptor(X.prototype,name); if(!d||!d.get) return;
    Object.defineProperty(X.prototype,name,{configurable:true,enumerable:d.enumerable,get:function(){
      var v=d.get.call(this);
      if(this.readyState!==4||!this.__nvq||!matchReq(ps,this.__nvq)) return v;
      if(v!==null&&typeof v==='object'){run(v);return v;}
      if(typeof v!=='string') return v;
      if(this.__nvS===v) return this.__nvO;
      var o; try{o=JSON.parse(v);}catch(e){return v;}
      this.__nvS=v; this.__nvO=run(o)?JSON.stringify(o):v; return this.__nvO;
    }});
  });
})();
