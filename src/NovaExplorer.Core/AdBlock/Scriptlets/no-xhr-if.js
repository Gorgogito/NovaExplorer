(function(){
  var needle="{{1}}", X=window.XMLHttpRequest;
  if(!X) return;
  /*COMMON*/
  var ps=props(A(needle,1));
  var open=X.prototype.open, send=X.prototype.send;
  X.prototype.open=function(m,u){this.__nvq={method:String(m).toUpperCase(),url:absUrl(u)};return open.apply(this,arguments);};
  X.prototype.send=function(){
    var q=this.__nvq;
    if(q&&matchReq(ps,q)){
      var x=this;
      ['readyState','status','statusText','response','responseText','responseURL'].forEach(function(k){
        var v=k==='readyState'?4:k==='status'?200:k==='statusText'?'OK':k==='responseURL'?q.url:'';
        try{Object.defineProperty(x,k,{configurable:true,get:function(){return v;}});}catch(e){}
      });
      setTimeout(function(){
        ['readystatechange','load','loadend'].forEach(function(n){try{x.dispatchEvent(new Event(n));}catch(e){}});
      },1);
      return;
    }
    return send.apply(this,arguments);
  };
})();
