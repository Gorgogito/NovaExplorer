(function(){
  var name="{{1}}", value="{{2}}", off="{{3}}", path="{{4}}";
  if(!name||name==="{{1}}"||value==="{{2}}") return;
  /*COMMON*/
  path=A(path,4)||'/';
  var c=encodeURIComponent(name)+'='+encodeURIComponent(value)+'; path='+path+'; SameSite=Lax';
  var secs=parseInt(A(off,3),10); if(secs>0) c+='; max-age='+secs;
  try{document.cookie=c;}catch(e){}
})();
