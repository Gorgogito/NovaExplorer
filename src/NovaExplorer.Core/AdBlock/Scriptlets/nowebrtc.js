(function(){
  /*COMMON*/
  ['RTCPeerConnection','webkitRTCPeerConnection'].forEach(function(n){
    if(!window[n]) return;
    var F=function(){
      return {close:noop,createDataChannel:function(){return {close:noop};},addEventListener:noop,removeEventListener:noop,
        createOffer:function(){return Promise.reject(new Error('blocked'));},setLocalDescription:function(){return Promise.resolve();}};
    };
    F.prototype={};
    try{window[n]=F;}catch(e){}
  });
})();
