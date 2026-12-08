(function(){
  var name="{{1}}", value="{{2}}", path="{{3}}";
  if(!name||name==="{{1}}"||value==="{{2}}") return;
  /*COMMON*/
  path=A(path,3); if(!path||path==='none') path='/';
  try{document.cookie=encodeURIComponent(name)+'='+encodeURIComponent(value)+'; path='+path+'; SameSite=Lax';}catch(e){}
})();
