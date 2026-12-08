// aliases: cookie-remover
(function(){
  var needle="{{1}}";
  /*COMMON*/
  var m=mk(A(needle,1));
  function run(){
    document.cookie.split(';').forEach(function(p){
      var n=p.split('=')[0].trim(); if(!n||!m(n)) return;
      var parts=location.hostname.split('.');
      for(var i=0;i<parts.length-1;i++){
        var d=parts.slice(i).join('.');
        document.cookie=n+'=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/; domain='+d;
        document.cookie=n+'=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/; domain=.'+d;
      }
      document.cookie=n+'=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/';
    });
  }
  run(); window.addEventListener('beforeunload',run);
})();
