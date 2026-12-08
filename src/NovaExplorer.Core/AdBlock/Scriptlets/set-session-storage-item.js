(function(){
  var key="{{1}}", value="{{2}}";
  if(!key||key==="{{1}}"||value==="{{2}}") return;
  try{sessionStorage.setItem(key,value==='emptyStr'?'':value);}catch(e){}
})();
