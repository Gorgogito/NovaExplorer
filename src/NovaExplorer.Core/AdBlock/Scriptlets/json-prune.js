(function(){
  var prune="{{1}}", need="{{2}}";
  if(!prune||prune==="{{1}}") return;
  /*COMMON*/
  var run=mkPruner(prune,A(need,2));
  JSON.parse=new Proxy(JSON.parse,{apply:function(t,th,a){var o=Reflect.apply(t,th,a);run(o);return o;}});
  if(window.Response&&Response.prototype.json)
    Response.prototype.json=new Proxy(Response.prototype.json,{apply:function(t,th,a){return Reflect.apply(t,th,a).then(function(o){run(o);return o;});}});
})();
