# ---- web_viewer（天河落共用片段，打包时内联进脚本）-------------------------------
# 单文件网页三维查看器模板（手写 WebGL1，不依赖任何第三方库、不联网）：环绕 / 漫游（WASD）、剖切高度、
# 按类别显示隐藏、点构件看属性、手机触摸。用法：wv_html(数据 JSON 字符串, 标题) -> 完整 HTML。
# 数据：{"title","bmin":[x,y,z],"bmax":[...],"cats":[名],"elems":[[id,类别序号,族/类型,楼层,标记]],
#        "batches":[{"cat":类别序号,"c":[r,g,b,a],"p":base64(Uint16 xyz 量化到包围盒),"e":base64(Uint32 每三角形一个构件序号)}]}
WV_HTML = r"""<!doctype html>
<html lang="zh-CN"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1,maximum-scale=1,user-scalable=no">
<title>__TITLE__</title>
<style>
html,body{margin:0;height:100%;overflow:hidden;background:#1b1f27;color:#e8ecf3;font:14px/1.5 "Microsoft YaHei",system-ui,sans-serif}
canvas{display:block;width:100%;height:100%;touch-action:none}
#bar{position:fixed;left:10px;top:10px;right:10px;display:flex;gap:6px;flex-wrap:wrap;align-items:center;pointer-events:none}
#bar>*{pointer-events:auto}
#bar b{font-size:15px;margin-right:6px;text-shadow:0 1px 3px #000}
button{background:#2b3240e6;color:#e8ecf3;border:1px solid #47506a;border-radius:8px;padding:5px 10px;font:inherit;cursor:pointer}
button.on{background:#2f6fe0;border-color:#5b8ff0}
#clipbox{display:flex;align-items:center;gap:6px;background:#2b3240e6;border:1px solid #47506a;border-radius:8px;padding:3px 8px}
#cats{position:fixed;left:10px;top:56px;max-height:60%;overflow:auto;background:#232934f2;border:1px solid #47506a;border-radius:10px;padding:8px 12px;display:none}
#cats label{display:block;white-space:nowrap}
#info{position:fixed;right:10px;bottom:10px;max-width:320px;background:#232934f2;border:1px solid #47506a;border-radius:10px;padding:10px 14px;display:none}
#info dt{opacity:.6;font-size:12px}#info dd{margin:0 0 4px;word-break:break-all}
#help{position:fixed;left:10px;bottom:10px;font-size:12px;opacity:.7;text-shadow:0 1px 2px #000}
</style></head><body>
<canvas id="cv"></canvas>
<div id="bar"><b id="ttl"></b>
<button id="bOrbit" class="on">环绕</button><button id="bWalk">漫游</button>
<button id="bCats">类别</button><button id="bXray">透视</button><button id="bHome">复位</button>
<span id="clipbox">剖切<input id="clip" type="range" min="0" max="1000" value="1000"></span></div>
<div id="cats"></div>
<dl id="info"></dl>
<div id="help"></div>
<script>
var THL = /*THL_DATA*/null;
(function(){
"use strict";
var cv=document.getElementById("cv"), gl=cv.getContext("webgl",{antialias:true});
if(!gl){document.body.textContent="这个浏览器不支持 WebGL，请换 Chrome / Edge / 手机微信打开。";return;}
document.getElementById("ttl").textContent=THL.title||"";
function b64(s){var bin=atob(s),n=bin.length,u=new Uint8Array(n);for(var i=0;i<n;i++)u[i]=bin.charCodeAt(i);return u.buffer;}
var bmin=THL.bmin,bmax=THL.bmax,span=[bmax[0]-bmin[0],bmax[1]-bmin[1],bmax[2]-bmin[2]];
var ctr=[(bmin[0]+bmax[0])/2,(bmin[1]+bmax[1])/2,(bmin[2]+bmax[2])/2];
var radius=Math.max(1,Math.sqrt(span[0]*span[0]+span[1]*span[1]+span[2]*span[2])/2);
function sh(type,src){var s=gl.createShader(type);gl.shaderSource(s,src);gl.compileShader(s);if(!gl.getShaderParameter(s,gl.COMPILE_STATUS))throw gl.getShaderInfoLog(s);return s;}
function prog(vs,fs){var p=gl.createProgram();gl.attachShader(p,sh(gl.VERTEX_SHADER,vs));gl.attachShader(p,sh(gl.FRAGMENT_SHADER,fs));gl.linkProgram(p);return p;}
var VS="attribute vec3 aP;attribute vec3 aN;attribute float aE;uniform mat4 uM;varying vec3 vN;varying float vE;varying float vZ;"+
 "void main(){vN=aN;vE=aE;vZ=aP.z;gl_Position=uM*vec4(aP,1.0);}";
var FS="precision mediump float;uniform vec4 uC;uniform vec3 uL;uniform float uSel;uniform float uClip;varying vec3 vN;varying float vE;varying float vZ;"+
 "void main(){if(vZ>uClip)discard;float d=abs(dot(normalize(vN),uL));vec3 c=uC.rgb*(0.45+0.55*d);"+
 "if(abs(vE-uSel)<0.5)c=mix(c,vec3(1.0,0.55,0.1),0.7);gl_FragColor=vec4(c,uC.a);}";
var PFS="precision mediump float;uniform float uClip;varying vec3 vN;varying float vE;varying float vZ;"+
 "void main(){if(vZ>uClip)discard;float i=vE+1.0;gl_FragColor=vec4(mod(i,256.0)/255.0,mod(floor(i/256.0),256.0)/255.0,floor(i/65536.0)/255.0,1.0);}";
var P=prog(VS,FS),PP=prog(VS,PFS);
var batches=[],ntri=0;
THL.batches.forEach(function(b){
 var q=new Uint16Array(b64(b.p)),e=new Uint32Array(b64(b.e)),nt=e.length,nv=nt*3;
 var pos=new Float32Array(nv*3),nor=new Float32Array(nv*3),ev=new Float32Array(nv);
 for(var i=0;i<nv*3;i++){var a=i%3;pos[i]=bmin[a]+q[i]/65535*span[a];}
 for(var t=0;t<nt;t++){var o=t*9;
  var ux=pos[o+3]-pos[o],uy=pos[o+4]-pos[o+1],uz=pos[o+5]-pos[o+2],vx=pos[o+6]-pos[o],vy=pos[o+7]-pos[o+1],vz=pos[o+8]-pos[o+2];
  var nx=uy*vz-uz*vy,ny=uz*vx-ux*vz,nz=ux*vy-uy*vx,l=Math.sqrt(nx*nx+ny*ny+nz*nz)||1;
  for(var k=0;k<3;k++){nor[o+k*3]=nx/l;nor[o+k*3+1]=ny/l;nor[o+k*3+2]=nz/l;ev[t*3+k]=e[t];}}
 function buf(a){var x=gl.createBuffer();gl.bindBuffer(gl.ARRAY_BUFFER,x);gl.bufferData(gl.ARRAY_BUFFER,a,gl.STATIC_DRAW);return x;}
 batches.push({cat:b.cat,c:b.c,n:nv,p:buf(pos),nn:buf(nor),e:buf(ev)});ntri+=nt;});
var hidden={},xray=false,sel=-1,clipZ=1e9;
// 相机
var mode="orbit",yaw=-0.8,pitch=0.5,dist=radius*2.2,tgt=ctr.slice(),eye=[0,0,0],fwdYaw=0,fwdPitch=0;
var walkPos=[ctr[0],bmin[1]-radius*0.2,bmin[2]+1.6];
function home(){yaw=-0.8;pitch=0.5;dist=radius*2.2;tgt=ctr.slice();}
function persp(f,a,n,fr){var t=1/Math.tan(f/2);return[t/a,0,0,0,0,t,0,0,0,0,(fr+n)/(n-fr),-1,0,0,2*fr*n/(n-fr),0];}
function look(e,c,u){var z=norm([e[0]-c[0],e[1]-c[1],e[2]-c[2]]),x=norm(cross(u,z)),y=cross(z,x);
 return[x[0],y[0],z[0],0,x[1],y[1],z[1],0,x[2],y[2],z[2],0,-dot(x,e),-dot(y,e),-dot(z,e),1];}
function mul(a,b){var r=new Array(16);for(var i=0;i<4;i++)for(var j=0;j<4;j++){var s=0;for(var k=0;k<4;k++)s+=a[k*4+j]*b[i*4+k];r[i*4+j]=s;}return r;}
function cross(a,b){return[a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]];}
function dot(a,b){return a[0]*b[0]+a[1]*b[1]+a[2]*b[2];}
function norm(a){var l=Math.sqrt(dot(a,a))||1;return[a[0]/l,a[1]/l,a[2]/l];}
function dirOf(y,p){return[Math.cos(p)*Math.cos(y),Math.cos(p)*Math.sin(y),Math.sin(p)];}
function matrix(){var w=cv.width,h=cv.height,v,pr;
 if(mode==="orbit"){var d=dirOf(yaw,pitch);eye=[tgt[0]+d[0]*dist,tgt[1]+d[1]*dist,tgt[2]+d[2]*dist];v=look(eye,tgt,[0,0,1]);pr=persp(0.9,w/h,Math.max(0.05,dist/500),dist+radius*4);}
 else{var f=dirOf(fwdYaw,fwdPitch);eye=walkPos.slice();v=look(eye,[eye[0]+f[0],eye[1]+f[1],eye[2]+f[2]],[0,0,1]);pr=persp(1.1,w/h,0.05,radius*6);}
 return mul(pr,v);}
function bind(p,b){var l;l=gl.getAttribLocation(p,"aP");gl.bindBuffer(gl.ARRAY_BUFFER,b.p);gl.enableVertexAttribArray(l);gl.vertexAttribPointer(l,3,gl.FLOAT,false,0,0);
 l=gl.getAttribLocation(p,"aN");if(l>=0){gl.bindBuffer(gl.ARRAY_BUFFER,b.nn);gl.enableVertexAttribArray(l);gl.vertexAttribPointer(l,3,gl.FLOAT,false,0,0);}
 l=gl.getAttribLocation(p,"aE");gl.bindBuffer(gl.ARRAY_BUFFER,b.e);gl.enableVertexAttribArray(l);gl.vertexAttribPointer(l,1,gl.FLOAT,false,0,0);}
var dirty=true;
function draw(){dirty=false;var w=cv.clientWidth*devicePixelRatio|0,h=cv.clientHeight*devicePixelRatio|0;if(cv.width!==w||cv.height!==h){cv.width=w;cv.height=h;}
 gl.viewport(0,0,w,h);gl.clearColor(0.106,0.122,0.153,1);gl.clear(gl.COLOR_BUFFER_BIT|gl.DEPTH_BUFFER_BIT);gl.enable(gl.DEPTH_TEST);
 var M=matrix();gl.useProgram(P);gl.uniformMatrix4fv(gl.getUniformLocation(P,"uM"),false,M);
 var L=norm([eye[0]-tgt[0]+radius*0.3,eye[1]-tgt[1]+radius*0.2,eye[2]-tgt[2]+radius]);if(mode!=="orbit")L=norm([0.3,0.2,1]);
 gl.uniform3fv(gl.getUniformLocation(P,"uL"),L);gl.uniform1f(gl.getUniformLocation(P,"uSel"),sel);gl.uniform1f(gl.getUniformLocation(P,"uClip"),clipZ);
 var uc=gl.getUniformLocation(P,"uC");
 for(var pass=0;pass<2;pass++){if(pass===1){gl.enable(gl.BLEND);gl.blendFunc(gl.SRC_ALPHA,gl.ONE_MINUS_SRC_ALPHA);gl.depthMask(false);}
  batches.forEach(function(b){if(hidden[b.cat])return;var a=xray?Math.min(b.c[3],0.25):b.c[3];if((a<0.99)!==(pass===1))return;
   gl.uniform4f(uc,b.c[0],b.c[1],b.c[2],a);bind(P,b);gl.drawArrays(gl.TRIANGLES,0,b.n);});}
 gl.disable(gl.BLEND);gl.depthMask(true);}
function loop(){if(mode==="walk")stepWalk();if(dirty)draw();requestAnimationFrame(loop);}
// 点选：离屏按构件序号上色读像素
var fb=null,rb=null,tx=null,fw=0,fh=0;
function pick(x,y){var w=cv.width,h=cv.height;if(!fb||fw!==w||fh!==h){fb=gl.createFramebuffer();tx=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,tx);
  gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,w,h,0,gl.RGBA,gl.UNSIGNED_BYTE,null);gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.NEAREST);
  rb=gl.createRenderbuffer();gl.bindRenderbuffer(gl.RENDERBUFFER,rb);gl.renderbufferStorage(gl.RENDERBUFFER,gl.DEPTH_COMPONENT16,w,h);
  gl.bindFramebuffer(gl.FRAMEBUFFER,fb);gl.framebufferTexture2D(gl.FRAMEBUFFER,gl.COLOR_ATTACHMENT0,gl.TEXTURE_2D,tx,0);gl.framebufferRenderbuffer(gl.FRAMEBUFFER,gl.DEPTH_ATTACHMENT,gl.RENDERBUFFER,rb);fw=w;fh=h;}
 gl.bindFramebuffer(gl.FRAMEBUFFER,fb);gl.viewport(0,0,w,h);gl.clearColor(0,0,0,0);gl.clear(gl.COLOR_BUFFER_BIT|gl.DEPTH_BUFFER_BIT);gl.enable(gl.DEPTH_TEST);
 gl.useProgram(PP);gl.uniformMatrix4fv(gl.getUniformLocation(PP,"uM"),false,matrix());gl.uniform1f(gl.getUniformLocation(PP,"uClip"),clipZ);
 batches.forEach(function(b){if(hidden[b.cat]||(xray&&b.c[3]<0.99))return;bind(PP,b);gl.drawArrays(gl.TRIANGLES,0,b.n);});
 var px=new Uint8Array(4);gl.readPixels(x*devicePixelRatio|0,h-(y*devicePixelRatio|0)-1,1,1,gl.RGBA,gl.UNSIGNED_BYTE,px);gl.bindFramebuffer(gl.FRAMEBUFFER,null);
 var id=px[0]+px[1]*256+px[2]*65536-1;return px[3]?id:-1;}
var info=document.getElementById("info");
function showInfo(i){sel=i;dirty=true;info.textContent="";if(i<0){info.style.display="none";return;}var e=THL.elems[i];
 [["类别",THL.cats[e[1]]],["族 / 类型",e[2]],["楼层",e[3]],["标记",e[4]],["Revit 构件 ID",String(e[0])]].forEach(function(kv){if(!kv[1])return;
  var dt=document.createElement("dt"),dd=document.createElement("dd");dt.textContent=kv[0];dd.textContent=kv[1];info.appendChild(dt);info.appendChild(dd);});
 info.style.display="block";}
// 输入
var keys={},drag=null,moved=0,touches={};
addEventListener("keydown",function(e){keys[e.key.toLowerCase()]=true;});addEventListener("keyup",function(e){keys[e.key.toLowerCase()]=false;});
function stepWalk(){var sp=(keys.shift?6:2.5)/60,f=dirOf(fwdYaw,0),r=[Math.sin(fwdYaw),-Math.cos(fwdYaw),0],m=[0,0,0],any=false;
 function add(v,s){m[0]+=v[0]*s;m[1]+=v[1]*s;m[2]+=v[2]*s;any=true;}
 if(keys.w||keys.arrowup)add(f,sp);if(keys.s||keys.arrowdown)add(f,-sp);if(keys.d||keys.arrowright)add(r,sp);if(keys.a||keys.arrowleft)add(r,-sp);
 if(keys.e)add([0,0,1],sp);if(keys.q)add([0,0,1],-sp);if(touchFwd){add(f,touchFwd*sp);}
 if(any){walkPos[0]+=m[0];walkPos[1]+=m[1];walkPos[2]+=m[2];dirty=true;}}
var touchFwd=0;
function rot(dx,dy){if(mode==="orbit"){yaw-=dx*0.008;pitch=Math.max(-1.5,Math.min(1.5,pitch+dy*0.008));}else{fwdYaw-=dx*0.004;fwdPitch=Math.max(-1.4,Math.min(1.4,fwdPitch-dy*0.004));}dirty=true;}
function pan(dx,dy){var d=dirOf(yaw,pitch),r=norm(cross([0,0,1],d)),u=cross(d,r),s=dist*0.0015;
 tgt[0]+=(-r[0]*dx+u[0]*dy)*s;tgt[1]+=(-r[1]*dx+u[1]*dy)*s;tgt[2]+=(-r[2]*dx+u[2]*dy)*s;dirty=true;}
function zoom(k){if(mode==="orbit"){dist=Math.max(0.3,dist*k);}else{var f=dirOf(fwdYaw,fwdPitch),s=(1-k)*20;walkPos[0]+=f[0]*s;walkPos[1]+=f[1]*s;walkPos[2]+=f[2]*s;}dirty=true;}
cv.addEventListener("pointerdown",function(e){if(e.pointerType==="touch")return;drag={x:e.clientX,y:e.clientY,b:e.button};moved=0;cv.setPointerCapture(e.pointerId);});
cv.addEventListener("pointermove",function(e){if(!drag)return;var dx=e.clientX-drag.x,dy=e.clientY-drag.y;drag.x=e.clientX;drag.y=e.clientY;moved+=Math.abs(dx)+Math.abs(dy);
 if(drag.b===2||drag.b===1||e.shiftKey&&mode==="orbit")pan(dx,dy);else rot(dx,dy);});
cv.addEventListener("pointerup",function(e){if(!drag)return;if(moved<4&&drag.b===0)showInfo(pick(e.clientX,e.clientY));drag=null;});
cv.addEventListener("contextmenu",function(e){e.preventDefault();});
cv.addEventListener("wheel",function(e){e.preventDefault();zoom(e.deltaY>0?1.12:1/1.12);},{passive:false});
cv.addEventListener("touchstart",function(e){e.preventDefault();for(var i=0;i<e.changedTouches.length;i++){var t=e.changedTouches[i];touches[t.identifier]={x:t.clientX,y:t.clientY,x0:t.clientX,y0:t.clientY};}},{passive:false});
cv.addEventListener("touchmove",function(e){e.preventDefault();var ids=Object.keys(touches);
 if(ids.length===1){var t=e.touches[0],o=touches[t.identifier];if(!o)return;rot(t.clientX-o.x,t.clientY-o.y);o.x=t.clientX;o.y=t.clientY;}
 else if(ids.length>=2){var a=e.touches[0],b=e.touches[1],oa=touches[a.identifier],ob=touches[b.identifier];if(!oa||!ob)return;
  var d0=Math.hypot(oa.x-ob.x,oa.y-ob.y),d1=Math.hypot(a.clientX-b.clientX,a.clientY-b.clientY);
  if(mode==="orbit"){zoom(d0/Math.max(1,d1));pan((a.clientX+b.clientX-oa.x-ob.x)/2,(a.clientY+b.clientY-oa.y-ob.y)/2);}
  else{touchFwd=Math.max(-1,Math.min(1,((a.clientY+b.clientY)/2-(oa.y0+ob.y0)/2)/-80));}
  oa.x=a.clientX;oa.y=a.clientY;ob.x=b.clientX;ob.y=b.clientY;}},{passive:false});
cv.addEventListener("touchend",function(e){for(var i=0;i<e.changedTouches.length;i++){var t=e.changedTouches[i],o=touches[t.identifier];
 if(o&&Object.keys(touches).length===1&&Math.hypot(t.clientX-o.x0,t.clientY-o.y0)<6)showInfo(pick(t.clientX,t.clientY));delete touches[t.identifier];}
 if(Object.keys(touches).length<2)touchFwd=0;},{passive:false});
// 按钮
function $(id){return document.getElementById(id);}
var help=$("help");
function setMode(m){mode=m;$("bOrbit").className=m==="orbit"?"on":"";$("bWalk").className=m==="walk"?"on":"";
 if(m==="walk"){var d=dirOf(yaw,pitch);walkPos=[eye[0],eye[1],Math.max(eye[2],bmin[2]+1.6)];fwdYaw=Math.atan2(-d[1],-d[0]);fwdPitch=Math.max(-0.5,-pitch);}
 help.textContent=m==="orbit"?"左键拖动旋转 · 右键/Shift 拖动平移 · 滚轮缩放 · 点构件看属性 · 手机：单指转、双指缩放平移":
  "W A S D 走动 · Q/E 升降 · Shift 跑 · 拖动转头 · 手机：单指转头、双指上推前进下拉后退";dirty=true;}
$("bOrbit").onclick=function(){setMode("orbit");};$("bWalk").onclick=function(){setMode("walk");};
$("bHome").onclick=function(){hidden={};xray=false;clipZ=1e9;$("bXray").className="";$("clip").value=1000;showInfo(-1);
 [].forEach.call($("cats").querySelectorAll("input"),function(c){c.checked=true;});home();setMode("orbit");};
$("bXray").onclick=function(){xray=!xray;this.className=xray?"on":"";dirty=true;};
var cats=$("cats");$("bCats").onclick=function(){var s=cats.style.display==="block";cats.style.display=s?"none":"block";this.className=s?"":"on";};
var used={};THL.batches.forEach(function(b){used[b.cat]=(used[b.cat]||0)+1;});
THL.cats.forEach(function(n,i){if(!used[i])return;var l=document.createElement("label"),c=document.createElement("input");c.type="checkbox";c.checked=true;
 c.onchange=function(){hidden[i]=!c.checked;dirty=true;};l.appendChild(c);l.appendChild(document.createTextNode(" "+n));cats.appendChild(l);});
$("clip").oninput=function(){var v=+this.value/1000;clipZ=v>=0.999?1e9:bmin[2]+span[2]*v;dirty=true;};
addEventListener("resize",function(){dirty=true;});
window.THL_STATS={triangles:ntri,batches:batches.length};
setMode("orbit");loop();
})();
</script></body></html>
"""


def wv_html(data_json, title):
    """把数据（JSON 字符串）和标题填进模板。数据里的 </ 转义，免得提前结束 <script>。"""
    t = title.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")
    return WV_HTML.replace("__TITLE__", t).replace("/*THL_DATA*/null", data_json.replace("</", "<\\/"))
