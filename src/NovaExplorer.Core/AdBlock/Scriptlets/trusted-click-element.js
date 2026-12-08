(function(){
  var sels="{{1}}", extra="{{2}}", delay="{{3}}";
  if(!sels||sels==="{{1}}") return;
  /*COMMON*/
  function split(s){var out=[],d=0,q='',cur='';for(var i=0;i<s.length;i++){var c=s[i];if(q){cur+=c;if(c===q)q='';continue;}if(c==='"'||c==="'"){q=c;cur+=c;continue;}if(c==='['||c==='(')d++;if(c===']'||c===')')d--;if(c===','&&d===0){out.push(cur.trim());cur='';continue;}cur+=c;}if(cur.trim())out.push(cur.trim());return out;}
  var list=split(sels), wait=parseInt(A(delay,3),10)||0, ex=A(extra,2);
  if(ex){
    var ok=ex.split(',').every(function(e){
      var i=e.indexOf(':'), k=e.slice(0,i).trim(), v=e.slice(i+1).trim(), n=v.split('=')[0], val=v.indexOf('=')>=0?v.slice(v.indexOf('=')+1):null;
      if(k==='cookie'){var m=document.cookie.split(';').map(function(x){return x.trim();}).filter(function(x){return x.split('=')[0]===n;})[0];return m!==undefined&&(val===null||m.slice(n.length+1)===val);}
      if(k==='localStorage'){try{var x=localStorage.getItem(n);return x!==null&&(val===null||x===val);}catch(e){return false;}}
      return true;
    });
    if(!ok) return;
  }
  var i=0, busy=false, stop=Date.now()+15000, obs;
  function step(){
    if(busy||i>=list.length) return;
    if(Date.now()>stop){if(obs)obs.disconnect();return;}
    var el; try{el=document.querySelector(list[i]);}catch(e){el=null;}
    if(!el) return;
    busy=true;
    setTimeout(function(){
      try{el.click();}catch(e){}
      i++; busy=false;
      if(i>=list.length){if(obs)obs.disconnect();} else step();
    },i===0?wait:0);
  }
  obs=new MutationObserver(step);
  function start(){obs.observe(document.documentElement||document,{childList:true,subtree:true});step();}
  if(document.documentElement) start(); else document.addEventListener('DOMContentLoaded',start);
})();
