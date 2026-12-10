function A(v,n){return v==='{{'+n+'}}'?'':v;}
function mk(p){
  p=(p===undefined||p===null)?'':String(p); var neg=false;
  if(p.charAt(0)==='!'){neg=true;p=p.slice(1);}
  var r=null, m=/^\/([\s\S]+)\/([a-z]*)$/.exec(p);
  if(m){try{r=new RegExp(m[1],m[2].replace(/[gy]/g,''));}catch(e){r=null;}}
  return function(s){
    s=(s===undefined||s===null)?'':String(s);
    var ok=!p?true:(r?r.test(s):s.indexOf(p)!==-1);
    return neg?!ok:ok;
  };
}
function rx(p,g){
  p=String(p); var m=/^\/([\s\S]+)\/([a-z]*)$/.exec(p);
  try{
    if(m) return new RegExp(m[1],m[2]);
    return new RegExp(p.replace(/[.*+?^$(){}|[\]\\]/g,'\\$&'),g?'g':'');
  }catch(e){return null;}
}
var PROPKEYS=['url','method','body','headers','mode','credentials','cache','redirect','referrer','referrerpolicy','integrity','keepalive','priority','type'];
function props(s){
  var out=[];
  String(s||'').split(/\s+/).filter(Boolean).forEach(function(t){
    var i=t.indexOf(':'), k='url', v=t;
    if(i>0&&PROPKEYS.indexOf(t.slice(0,i).toLowerCase())>=0){k=t.slice(0,i).toLowerCase();v=t.slice(i+1);}
    out.push([k,mk(v)]);
  });
  return out;
}
function absUrl(u){try{return new URL(String(u),location.href).href;}catch(e){return String(u);}}
function reqProps(input,init){
  var u=typeof input==='string'?input:((input&&input.url)||String(input));
  var o={url:absUrl(u),method:String((init&&init.method)||(input&&input.method)||'GET').toUpperCase()};
  if(init) for(var k in init){
    try{var v=init[k]; o[k.toLowerCase()]=(v!==null&&typeof v==='object')?JSON.stringify(v):String(v);}catch(e){}
  }
  return o;
}
function matchReq(ps,o){return ps.every(function(p){return p[1](o[p[0]]);});}
// Una propiedad nueva en un prototipo (p. ej. Object.prototype.x) NO debe ser enumerable: aparecería en todos los
// bucles for..in de la página y la rompería (Outlook: "a[e] is not a function"). Si ya existe, se respeta.
function enumFor(o,p){
  try{
    var d=Object.getOwnPropertyDescriptor(o,p); if(d) return d.enumerable;
    if(o===Object.prototype||(o.constructor&&o.constructor.prototype===o)) return false;
  }catch(e){}
  return true;
}
function walk(owner,pp,onLeaf){
  var p=pp[0], cur;
  try{cur=owner[p];}catch(e){return;}
  if(pp.length===1){onLeaf(owner,p,cur);return;}
  if(cur!==null&&(typeof cur==='object'||typeof cur==='function')){walk(cur,pp.slice(1),onLeaf);return;}
  // Aún no existe: se intercepta la asignación. Si otro scriptlet ya interceptó esta misma propiedad, se encadena
  // (si no, la última regla sobrescribiría a las anteriores y solo una seguiría activa).
  var prev=null; try{prev=Object.getOwnPropertyDescriptor(owner,p);}catch(e){}
  var prevSet=prev&&typeof prev.set==='function'?prev.set:null;
  var val=cur;
  try{Object.defineProperty(owner,p,{configurable:true,enumerable:enumFor(owner,p),
    get:function(){return val;},
    set:function(v){
      val=v;
      if(prevSet){try{prevSet.call(owner,v);}catch(e){}}
      if(v!==null&&(typeof v==='object'||typeof v==='function'))walk(v,pp.slice(1),onLeaf);
    }});}catch(e){}
}
function mkPruner(prune,need){
  var P=String(prune).split(/ +/).filter(Boolean), N=String(need).split(/ +/).filter(Boolean);
  function get(o,path){
    var ps=path.split('.');
    for(var i=0;i<ps.length;i++){if(o===null||typeof o!=='object')return undefined;o=o[ps[i]];}
    return o;
  }
  function del(o,ps){
    if(o===null||typeof o!=='object')return false;
    var k=ps[0], ch=false;
    if(ps.length===1){
      if(k==='[]'||k==='[-]'||k==='*')return false;
      if(Object.prototype.hasOwnProperty.call(o,k)){delete o[k];return true;}
      return false;
    }
    if(k==='[]'||k==='[-]'){
      if(!Array.isArray(o))return false;
      for(var i=o.length-1;i>=0;i--) ch=del(o[i],ps.slice(1))||ch;
      return ch;
    }
    if(k==='*'){Object.keys(o).forEach(function(kk){ch=del(o[kk],ps.slice(1))||ch;});return ch;}
    return del(o[k],ps.slice(1));
  }
  return function(o){
    if(o===null||typeof o!=='object')return false;
    if(N.length&&!N.every(function(n){return get(o,n)!==undefined;}))return false;
    var ch=false; P.forEach(function(p){ch=del(o,p.split('.'))||ch;}); return ch;
  };
}
function stackHas(m){try{return m(new Error().stack||'');}catch(e){return false;}}
function noop(){}
