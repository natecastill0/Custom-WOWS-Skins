// lepanto_core.mjs - engine of the Lepanto skin maker (no UI). Browser-only (needs canvas, Image, createImageBitmap).
// Usage:
//   import {buildSkin,packZip,DEFAULTS,BUILTIN} from './lepanto_core.mjs';
//   const files = await buildSkin(inputs, options, hooks);   // -> {filename: Uint8Array}
//   inputs : {'hull_pattern.png':ArrayBuffer, 'deck_pattern.png':..., 'super_pattern.png':..., 'gun_pattern.png':..., 'character.png':..., 'character2.png':...}
//            (optional overrides: any original texture name -> ArrayBuffer of the real .dd0/.dds file)
//   options: see DEFAULTS.   hooks: {status(msg,isError), preview(kind,rgbaUint8ClampedArray,width)}  kind = 'hull' | 'super'
//   const zipBytes = await packZip(files, JSZip);   // folder layout of res_mods
let F={},O={},H={};
const BI={
'ISB007_Lepanto_1945_a.dd0':{h:'RERTIHwAAAAHEAAAABAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACAAAAAEAAAARFhUMQAAAAAAAAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAA=',n:8388736,u:'/_blob/2b0fea87340517bac8afcdab5ccf80ee'},
'ISB007_Lepanto_1945_a.dd1':{h:'RERTIHwAAAAHEAAAAAgAAAAIAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACAAAAAEAAAARFhUMQAAAAAAAAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAA=',n:2097280},
'ISB007_Lepanto_1945_a.dd2':{h:'RERTIHwAAAAHEAAAAAQAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACAAAAAEAAAARFhUMQAAAAAAAAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAA=',n:524416},
'ISB007_Lepanto_1945_a.dds':{h:'RERTIHwAAAAHEAIAAAIAAAACAAAAAAAAAAAAAAoAAAADAAAAUUhERAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACAAAAAEAAAARFhUMQAAAAAAAAAAAAAAAAAAAAAAAAAACBBAAAAAAAAAAAAAAAAAAAAAAAA=',n:174904},
'ISB007_Lepanto_1945_DeckHouse_a.dd0':{h:'RERTIHwAAAAHEAAAABAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACAAAAAEAAAARFhUMQAAAAAAAAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAA=',n:8388736,u:'/_blob/036876394ed35094ddc7809f6af74801'},
'IGM068_381mm_50_quad_OTTO_a.dd0':{h:'RERTIHwAAAAHEAAAAAQAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACAAAAAEAAAARFhUMQAAAAAAAAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAA=',n:524416,u:'/_blob/f166804c3b77f6771589c10001d7bb22'},
'IGM068_381mm_50_quad_OTTO_a.dds':{h:'RERTIHwAAAAHEAIAAAIAAAACAAAAAAAAAAAAAAoAAAABAAAAUUhERAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACAAAAAEAAAARFhUMQAAAAAAAAAAAAAAAAAAAAAAAAAACBBAAAAAAAAAAAAAAAAAAAAAAAA=',n:174904},
'IGS014_152mm55_barrels_3_M1936_a.dds':{h:'RERTIHwAAAAHEAIAAAIAAAACAAAAAAAAAAAAAAoAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACAAAAAEAAAARFhUMQAAAAAAAAAAAAAAAAAAAAAAAAAACBBAAAAAAAAAAAAAAAAAAAAAAAA=',n:174904,u:'/_blob/18200989efc7e3382ca249cd12eeee0a'},
'IGS034_90mm50_barrels_2_M1939_a.dds':{h:'RERTIHwAAAAHEAIAAAIAAAACAAAAAAAAAAAAAAoAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACAAAAAEAAAARFhUMQAAAAAAAAAAAAAAAAAAAAAAAAAACBBAAAAAAAAAAAAAAAAAAAAAAAA=',n:174904,u:'/_blob/6a94ab20316acf27aa865064d997f305'},
};
async function loadBuiltins(){const todo=[];for(const[k,v]of Object.entries(BI)){if(F[k])continue;const hdr=Uint8Array.from(atob(v.h),c=>c.charCodeAt(0));
 if(!v.u){F[k]={hdr,byteLength:v.n};continue}
 todo.push(async()=>{await say('Loading built-in texture '+k+'…');const im=new Image();im.src=v.u;await im.decode();const c=document.createElement('canvas');c.width=im.naturalWidth;c.height=im.naturalHeight;const x=c.getContext('2d');x.drawImage(im,0,0);const d=x.getImageData(0,0,c.width,c.height).data;F[k]={w:c.width,h:c.height,d,hdr,byteLength:v.n}})}
 for(const f of todo)await f()}            // filename -> ArrayBuffer
const HULL='ISB007_Lepanto_1945_a',DH='ISB007_Lepanto_1945_DeckHouse_a',MB='IGM068_381mm_50_quad_OTTO_a',S1='IGS014_152mm55_barrels_3_M1936_a',S2='IGS034_90mm50_barrels_2_M1939_a';
const DIRS={ship:'res_mods/content/gameplay/italy/ship/battleship/textures/',main:'res_mods/content/gameplay/italy/gun/main/textures/',sec:'res_mods/content/gameplay/italy/gun/secondary/textures/'};
const DEF_PL=[['F port bow',1200,3799,290,false],['F port bow',3000,3799,290,false],['E stbd bow',1200,3356,270,true],['E stbd bow',3000,3356,270,true],['C port mid',2600,2630,185,false],['D stbd mid',2600,2968,180,true]];
const DECKPOLY=[[0,1476],[1287,1576],[2191,1776],[2775,2060],[2775,2163],[1867,2635],[48,2763],[0,2731]];
const DECKS=[DECKPOLY,[[2266,500],[2300,373],[3442,27],[4095,24],[4095,1190],[3650,1170],[3000,1040],[2500,880],[2303,787],[2266,657]],[[3220,1120],[3680,1120],[3720,1700],[3700,1900],[3400,1930],[3300,1500]]];
const DEFAULTS={sat:1.3,gam:.78,con:1.1,hs:.4,ds:.55,ss:.48,iv:.45,cu:'#5c1422',cd:'#46261c',cs:'#0c1a36',
 targets:{hull:true,super:true,guns:true},deckPattern:true,clip:true,
 placements:DEF_PL,deckPlacements:[['deck stripes',1750,2130,640,true,180]]};
const hex=h=>[1,3,5].map(i=>parseInt(h.substr(i,2),16));
const has=n=>!!F[n];
const tick=()=>new Promise(r=>setTimeout(r,15));
const say=async(m,e)=>{if(H.status)H.status(m,e);await tick()};
// ---------- DDS
function decodeDXT1(buf){if(buf.d)return{w:buf.w,h:buf.h,d:buf.d};const dv=new DataView(buf);if(dv.getUint32(0,true)!==0x20534444)throw Error('Not a DDS file');
 if(String.fromCharCode(...new Uint8Array(buf,84,4))!=='DXT1')throw Error('Only DXT1 DDS is supported');
 const h=dv.getUint32(12,true),w=dv.getUint32(16,true),o=new Uint8ClampedArray(w*h*4);let p=128;const c=[0,0,0,0].map(()=>[0,0,0]);
 const un=v=>[(v>>11&31)*255/31,(v>>5&63)*255/63,(v&31)*255/31];
 for(let by=0;by<h;by+=4)for(let bx=0;bx<w;bx+=4){const c0=dv.getUint16(p,true),c1=dv.getUint16(p+2,true),bits=dv.getUint32(p+4,true);p+=8;
  const a=un(c0),b=un(c1);c[0]=a;c[1]=b;
  if(c0>c1){c[2]=a.map((v,i)=>(2*v+b[i])/3);c[3]=a.map((v,i)=>(v+2*b[i])/3)}else{c[2]=a.map((v,i)=>(v+b[i])/2);c[3]=[0,0,0]}
  for(let i=0;i<16;i++){const q=c[bits>>(2*i)&3],j=((by+(i>>2))*w+bx+(i&3))*4;o[j]=q[0];o[j+1]=q[1];o[j+2]=q[2];o[j+3]=255}}
 let sp=0,cnt=0;for(let i=0;i<o.length;i+=4*997){sp+=Math.max(o[i],o[i+1],o[i+2])-Math.min(o[i],o[i+1],o[i+2]);cnt++}
 if(sp/cnt>80)throw Error('One of the files is the rainbow test grid, not the original game texture. Re-extract the originals with the WoWS Toolkit (Resource Unpacker > Packages) instead of taking them from res_mods.');
 return{w,h,d:o}}
function encodeDXT1(d,w,h){const bw=Math.max(1,w>>2),bh=Math.max(1,h>>2),out=new Uint8Array(bw*bh*8),dv=new DataView(out.buffer);let p=0;
 const px=new Uint8Array(48),pal=new Int32Array(12);
 const pk=(r,g,b)=>((r*31/255+.5|0)<<11)|((g*63/255+.5|0)<<5)|(b*31/255+.5|0);
 for(let by=0;by<bh;by++)for(let bx=0;bx<bw;bx++){
  let mn=[255,255,255],mx=[0,0,0];
  for(let i=0;i<16;i++){const x=Math.min(w-1,bx*4+(i&3)),y=Math.min(h-1,by*4+(i>>2)),j=(y*w+x)*4;for(let k=0;k<3;k++){const v=d[j+k];px[i*3+k]=v;if(v<mn[k])mn[k]=v;if(v>mx[k])mx[k]=v}}
  const lo=mn.map((v,k)=>v+(mx[k]-v)/16),hi=mx.map((v,k)=>v-(mx[k]-v)/16);
  let c0=pk(hi[0],hi[1],hi[2]),c1=pk(lo[0],lo[1],lo[2]),idx=0;
  if(c0<c1){const t=c0;c0=c1;c1=t}
  if(c0!==c1){const u=v=>[(v>>11&31)*255/31,(v>>5&63)*255/63,(v&31)*255/31],a=u(c0),b=u(c1),
    P=[a,b,a.map((v,i)=>(2*v+b[i])/3),a.map((v,i)=>(v+2*b[i])/3)];
   for(let i=0;i<16;i++){let best=0,bd=1e9;for(let q=0;q<4;q++){const e0=px[i*3]-P[q][0],e1=px[i*3+1]-P[q][1],e2=px[i*3+2]-P[q][2],dd=e0*e0+e1*e1+e2*e2;if(dd<bd){bd=dd;best=q}}idx|=best<<(2*i)}}
  dv.setUint16(p,c0,true);dv.setUint16(p+2,c1,true);dv.setUint32(p+4,idx>>>0,true);p+=8}
 return out}
function half(d,w,h){const nw=Math.max(1,w>>1),nh=Math.max(1,h>>1),o=new Uint8ClampedArray(nw*nh*4);
 for(let y=0;y<nh;y++)for(let x=0;x<nw;x++){const x1=Math.min(w-1,2*x+1),y1=Math.min(h-1,2*y+1),A=(2*y*w+2*x)*4,B=(2*y*w+x1)*4,C=(y1*w+2*x)*4,D=(y1*w+x1)*4,j=(y*nw+x)*4;
  for(let k=0;k<4;k++)o[j+k]=(d[A+k]+d[B+k]+d[C+k]+d[D+k]+2)>>2}return{d:o,w:nw,h:nh}}
function makeDDS(fin,W,size,mips,hdrBuf,name,parts){
 let cur={d:fin,w:W,h:W};while(cur.w>size)cur=half(cur.d,cur.w,cur.h);
 const chunks=[];let n=0;for(let l=0;l<=mips;l++){const e=encodeDXT1(cur.d,cur.w,cur.h);chunks.push(e);n+=e.length;if(l<mips)cur=half(cur.d,cur.w,cur.h)}
 if(128+n!==hdrBuf.byteLength)throw Error(`${name}: size mismatch (${128+n} vs original ${hdrBuf.byteLength}). Is the original the right file?`);
 const out=new Uint8Array(128+n);out.set(hdrBuf.hdr||new Uint8Array(hdrBuf,0,128));
 if(parts!=null)new DataView(out.buffer).setUint32(32,parts,true);
 let o=128;chunks.forEach(c=>{out.set(c,o);o+=c.length});return out}

// ---------- image helpers
function blur(a,w,h,r,n=1){const t=new Float32Array(a.length),k=2*r+1,cl=v=>v<0?0:v>=w?w-1:v;
 for(let it=0;it<n;it++){
  for(let y=0;y<h;y++){const b=y*w;let s=0;for(let i=-r;i<=r;i++)s+=a[b+cl(i)];
   for(let x=0;x<w;x++){t[b+x]=s/k;s+=a[b+cl(x+r+1)]-a[b+cl(x-r)]}}
  const cs=new Float32Array(w),rc=v=>v<0?0:v>=h?h-1:v;
  for(let i=-r;i<=r;i++){const b=rc(i)*w;for(let x=0;x<w;x++)cs[x]+=t[b+x]}
  for(let y=0;y<h;y++){const b=y*w,ad=rc(y+r+1)*w,sb=rc(y-r)*w;for(let x=0;x<w;x++){a[b+x]=cs[x]/k;cs[x]+=t[ad+x]-t[sb+x]}}}
 return a}
const lin=new Float32Array(256).map((_,i)=>{const c=i/255;return c<=.04045?c/12.92:Math.pow((c+.055)/1.055,2.4)});
function lab(r,g,b,o){r=lin[r];g=lin[g];b=lin[b];
 const x=(.4124*r+.3576*g+.1805*b)/.9505,y=.2126*r+.7152*g+.0722*b,z=(.0193*r+.1192*g+.9505*b)/1.089;
 const f=v=>v>.008856?Math.cbrt(v):7.787*v+16/116,fx=f(x),fy=f(y),fz=f(z);
 o[0]=(116*fy-16)*2.55;o[1]=500*(fx-fy);o[2]=200*(fy-fz)}
function classify(d,n,refs){const R=refs.map(c=>{const o=[0,0,0];lab(c[0],c[1],c[2],o);return o}),cls=new Uint8Array(n),o=[0,0,0];
 for(let i=0;i<n;i++){lab(d[i*4],d[i*4+1],d[i*4+2],o);let bi=0,bd=1e9;for(let k=0;k<R.length;k++){const a=o[0]-R[k][0],b=o[1]-R[k][1],c=o[2]-R[k][2],dd=a*a+b*b+c*c;if(dd<bd){bd=dd;bi=k}}cls[i]=bi}return cls}
function maskOf(test,n,W,H,r=3){const m=new Float32Array(n);for(let i=0;i<n;i++)m[i]=test(i)?1:0;blur(m,W,H,r,2);for(let i=0;i<n;i++)m[i]=m[i]>.5?1:0;return blur(m,W,H,1,2)}
function lumaOf(d,n){const L=new Float32Array(n);for(let i=0;i<n;i++)L[i]=.299*d[i*4]+.587*d[i*4+1]+.114*d[i*4+2]+1;return L}
function meanL(L,m){let s=0,c=0;for(let i=0;i<L.length;i++)if(m[i]>.5){s+=L[i];c++}return c?s/c:128}
function blurred(L,W,H,s){return blur(Float32Array.from(L),W,H,s,2)}
const cl=(v,a,b)=>v<a?a:v>b?b:v;
function paint(o,m,W,H,f){const c=[0,0,0],n=W*H;for(let y=0,i=0;y<H;y++)for(let x=0;x<W;x++,i++){const a=m[i];if(a<.003)continue;f(i,x,y,c);const j=i*4,b=1-a;o[j]=o[j]*b+c[0]*a;o[j+1]=o[j+1]*b+c[1]*a;o[j+2]=o[j+2]*b+c[2]*a}}
async function bmp(name){return createImageBitmap(new Blob([F[name]]))}
async function makeTile(name,scale,mix){const b=await bmp(name),w=Math.max(1,Math.round(b.width*scale)),h=Math.max(1,Math.round(b.height*scale)),c=document.createElement('canvas');c.width=w;c.height=h;
 const x=c.getContext('2d');x.imageSmoothingQuality='high';x.drawImage(b,0,0,w,h);const d=x.getImageData(0,0,w,h).data;
 if(mix)for(let i=0;i<d.length;i+=4)for(let k=0;k<3;k++)d[i+k]=d[i+k]*(1-mix[3])+mix[k]*mix[3];
 return{w,h,d}}
const tl=(T,x,y)=>((y%T.h)*T.w+x%T.w)*4;
function grade(d,sat,gam,con){for(let i=0;i<d.length;i+=4){const r=d[i],g=d[i+1],b=d[i+2],mx=Math.max(r,g,b),mn=Math.min(r,g,b);if(mx===0)continue;
 let s=Math.min(1,(mx-mn)/mx*sat),v=Math.pow(mx/255,gam);v=cl((v-.5)*con+.5,0,1);const rg=mx-mn;
 d[i]=255*v*(1-s*(1-(rg?(r-mn)/rg:1)));d[i+1]=255*v*(1-s*(1-(rg?(g-mn)/rg:1)));d[i+2]=255*v*(1-s*(1-(rg?(b-mn)/rg:1)))}}
// ---------- character cutout
async function cutChar(nm='character.png'){const b=await bmp(nm),W=b.width,H=b.height,c=document.createElement('canvas');c.width=W;c.height=H;const x=c.getContext('2d');x.drawImage(b,0,0);
 const im=x.getImageData(0,0,W,H),d=im.data,n=W*H,mn=new Uint8Array(n);for(let i=0;i<n;i++)mn[i]=Math.min(d[i*4],d[i*4+1],d[i*4+2]);
 const bg=new Uint8Array(n),st=new Int32Array(n);let sp=0;
 const fill=(seed,test,mark,list)=>{sp=0;st[sp++]=seed;mark[seed]=1;let cnt=0;while(sp){const i=st[--sp];cnt++;if(list)list.push(i);const px=i%W,py=(i/W)|0;
  if(px>0&&!mark[i-1]&&test(i-1)){mark[i-1]=1;st[sp++]=i-1}if(px<W-1&&!mark[i+1]&&test(i+1)){mark[i+1]=1;st[sp++]=i+1}
  if(py>0&&!mark[i-W]&&test(i-W)){mark[i-W]=1;st[sp++]=i-W}if(py<H-1&&!mark[i+W]&&test(i+W)){mark[i+W]=1;st[sp++]=i+W}}return cnt};
 const t1=i=>mn[i]>=238;
 for(let x2=0;x2<W;x2++)for(const y2 of[0,H-1]){const i=y2*W+x2;if(t1(i)&&!bg[i])fill(i,t1,bg)}
 for(let y2=0;y2<H;y2++)for(const x2 of[0,W-1]){const i=y2*W+x2;if(t1(i)&&!bg[i])fill(i,t1,bg)}
 const seen=new Uint8Array(n),t2=i=>mn[i]>=251&&!bg[i];
 for(let i=0;i<n;i++)if(t2(i)&&!seen[i]){const lst=[];if(fill(i,t2,seen,lst)>600)lst.forEach(k=>bg[k]=1)}
 const a=new Float32Array(n);for(let i=0;i<n;i++)a[i]=bg[i]?0:1;blur(a,W,H,1,2);
 let x0=W,x1=0,y0=H,y1=0;for(let i=0;i<n;i++)if(a[i]>.5){const px=i%W,py=(i/W)|0;if(px<x0)x0=px;if(px>x1)x1=px;if(py<y0)y0=py;if(py>y1)y1=py}
 const cw=x1-x0+1,ch=y1-y0+1,o=document.createElement('canvas');o.width=cw;o.height=ch;const oc=o.getContext('2d'),oi=oc.createImageData(cw,ch);
 for(let y2=0;y2<ch;y2++)for(let x2=0;x2<cw;x2++){const s=(y0+y2)*W+x0+x2,t=(y2*cw+x2)*4;oi.data[t]=d[s*4];oi.data[t+1]=d[s*4+1];oi.data[t+2]=d[s*4+2];oi.data[t+3]=a[s]*255}
 oc.putImageData(oi,0,0);return o}
function stamp(out,W,cv,cx,cy,th,flip){const tw=Math.round(cv.width*th/cv.height),c=document.createElement('canvas');c.width=tw;c.height=th;const x=c.getContext('2d');x.imageSmoothingQuality='high';
 if(flip){x.translate(tw,0);x.scale(-1,1)}x.drawImage(cv,0,0,tw,th);const d=x.getImageData(0,0,tw,th).data,xa=Math.round(cx-tw/2),ya=Math.round(cy-th/2);
 for(let y=0;y<th;y++)for(let xx=0;xx<tw;xx++){const a=d[(y*tw+xx)*4+3]/255;if(!a)continue;const px=xa+xx,py=ya+y;if(px<0||py<0||px>=W||py>=W)continue;const j=(py*W+px)*4,s=(y*tw+xx)*4;
  for(let k=0;k<3;k++)out[j+k]=out[j+k]*(1-a)+d[s+k]*a}}

function stamp2(out,W,cv,cx,cy,th,flip,rot,clip){const tw=Math.round(cv.width*th/cv.height),D=Math.ceil(Math.hypot(tw,th)),c=document.createElement('canvas');c.width=c.height=D;const x=c.getContext('2d');x.imageSmoothingQuality='high';
 x.translate(D/2,D/2);x.rotate((rot||0)*Math.PI/180);if(flip)x.scale(-1,1);x.drawImage(cv,-tw/2,-th/2,tw,th);
 const d=x.getImageData(0,0,D,D).data,xa=Math.round(cx-D/2),ya=Math.round(cy-D/2);
 for(let y=0;y<D;y++)for(let xx=0;xx<D;xx++){let a=d[(y*D+xx)*4+3]/255;if(!a)continue;const px=xa+xx,py=ya+y;if(px<0||py<0||px>=W||py>=W)continue;if(clip)a*=clip[py*W+px];if(!a)continue;const j=(py*W+px)*4,s=(y*D+xx)*4;for(let k=0;k<3;k++)out[j+k]=out[j+k]*(1-a)+d[s+k]*a}}
function polyMask(pts,W){const c=document.createElement('canvas');c.width=c.height=W;const x=c.getContext('2d');x.fillStyle='#fff';x.beginPath();pts.forEach((p,i)=>i?x.lineTo(p[0],p[1]):x.moveTo(p[0],p[1]));x.fill();const d=x.getImageData(0,0,W,W).data,m=new Float32Array(W*W);for(let i=0;i<m.length;i++)m[i]=d[i*4]/255;return blur(m,W,W,2,1)}
// ---------- builders
const RES={};
async function buildHull(){
 await say('Hull: decoding…');const o=decodeDXT1(F[HULL+'.dd0']),W=o.w,n=W*o.h,src=o.d,out=new Uint8ClampedArray(src);
 const L=lumaOf(src,n);
 await say('Hull: classifying regions…');
 const names=['hull1','hull2','olive1','olive2','dark','black','white'],cls=classify(src,n,[[112,136,148],[101,121,129],[79,76,60],[94,91,77],[60,64,63],[38,38,36],[174,176,176]]);
 const set=(...k)=>{const s=k.map(x=>names.indexOf(x));return i=>s.includes(cls[i])};
 await say('Hull: painting hull sides…');
 const mh=maskOf(set('hull1','hull2'),n,W,W),Tl=await makeTile('hull_pattern.png',O.hs),Lb=blurred(L,W,W,10);
 paint(out,mh,W,W,(i,x,y,c)=>{const t=tl(Tl,x,y),k=cl(L[i]/(Lb[i]+1),.55,1.35);c[0]=Tl.d[t]*k;c[1]=Tl.d[t+1]*k;c[2]=Tl.d[t+2]*k});
 await say('Hull: waterline band…');
 const mo=maskOf(set('olive1','olive2'),n,W,W),uw=hex(O.cu),mo_=meanL(L,mo);
 paint(out,mo,W,W,(i,x,y,c)=>{const k=cl(L[i]/mo_,.5,1.5);c[0]=uw[0]*k;c[1]=uw[1]*k;c[2]=uw[2]*k});
 if(has('deck_pattern.png')){await say('Hull: deck areas…');const md=maskOf(set('dark'),n,W,W),Td=await makeTile('deck_pattern.png',O.ds),Lb2=blurred(L,W,W,14);
  paint(out,md,W,W,(i,x,y,c)=>{const t=tl(Td,x,y),k=cl(L[i]/(Lb2[i]+1),.5,1.4);c[0]=Td.d[t]*k;c[1]=Td.d[t+1]*k;c[2]=Td.d[t+2]*k})}
 const mb=maskOf(set('black'),n,W,W,2),dp=hex(O.cd),mb_=meanL(L,mb);
 paint(out,mb,W,W,(i,x,y,c)=>{const k=cl(L[i]/mb_,.6,2.2);c[0]=dp[0]*k;c[1]=dp[1]*k;c[2]=dp[2]*k});
 if(has('character.png')){await say('Hull: placing characters…');const cv=await cutChar();const pl=O.placements;
  pl.forEach(p=>stamp(out,W,cv,p[1],p[2],p[3],p[4]))}
 await say('Hull: colour grade…');grade(out,O.sat,O.gam,O.con);if(H.preview)H.preview('hull',out,W);
 const files={};
 for(const[e,s,m]of[['dd0',4096,0],['dd1',2048,0],['dd2',1024,0],['dds',512,9]]){await say(`Hull: compressing .${e}…`);files[`${HULL}.${e}`]=makeDDS(out,W,s,m,F[`${HULL}.${e}`],`${HULL}.${e}`)}
 return files}

async function buildSuper(){
 await say('Superstructure: decoding…');const o=decodeDXT1(F[DH+'.dd0']),W=o.w,n=W*o.h,src=o.d,out=new Uint8ClampedArray(src),L=lumaOf(src,n);
 const cls=classify(src,n,[[112,136,148],[101,121,129],[60,64,63],[160,50,50],[190,190,190],[105,85,65],[79,76,60],[30,30,30],[120,70,50]]);
 await say('Superstructure: painting walls…');
 const mw=maskOf(i=>cls[i]<2,n,W,W),md=maskOf(i=>cls[i]===2,n,W,W),im=O.iv,T=await makeTile('super_pattern.png',O.ss,[240,228,205,im]),Lb=blurred(L,W,W,4),mwL=meanL(L,mw);
 paint(out,mw,W,W,(i,x,y,c)=>{const t=tl(T,x,y),k=cl(L[i]/(Lb[i]+1),.4,1.45)*Math.pow(cl(L[i]/mwL,.55,1.25),.6);c[0]=T.d[t]*k;c[1]=T.d[t+1]*k;c[2]=T.d[t+2]*k});
 const sd=hex(O.cs),mdL=meanL(L,md);
 paint(out,md,W,W,(i,x,y,c)=>{const k=cl(L[i]/mdL,.55,1.7);c[0]=sd[0]*k;c[1]=sd[1]*k;c[2]=sd[2]*k});
 if(O.deckPattern&&has('deck_pattern.png')){await say('Superstructure: deck pattern…');const Td=await makeTile('deck_pattern.png',O.ds),Ld=blurred(L,W,W,14),mk=new Float32Array(W*W);
  for(const p of DECKS){const m=polyMask(p,W);for(let i=0;i<m.length;i++)if(m[i]>mk[i])mk[i]=m[i]}
  paint(out,mk,W,W,(i,x,y,c)=>{const t=tl(Td,x,y),k=cl(L[i]/(Ld[i]+1),.5,1.4);c[0]=Td.d[t]*k;c[1]=Td.d[t+1]*k;c[2]=Td.d[t+2]*k})}
 if(has('character2.png')){await say('Superstructure: placing deck character…');const cv=await cutChar('character2.png');const pl=O.deckPlacements;
  const clip=O.clip?polyMask(DECKPOLY,W):null;pl.forEach(p=>stamp2(out,W,cv,p[1],p[2],p[3],p[4],p[5],clip))}
 grade(out,O.sat,O.gam,O.con);if(H.preview)H.preview('super',out,W);
 const files={},src2={dd0:F[DH+'.dd0'],dd1:F[DH+'.dd1']||F[HULL+'.dd1'],dd2:F[DH+'.dd2']||F[HULL+'.dd2'],dds:F[DH+'.dds']||F[HULL+'.dds']};
 for(const[e,s,m]of[['dd0',4096,0],['dd1',2048,0],['dd2',1024,0],['dds',512,9]]){
  if(!src2[e]){await say(`Superstructure: skipped .${e} (needs hull .${e} for its header)`);continue}
  await say(`Superstructure: compressing .${e}…`);files[`${DH}.${e}`]=makeDDS(out,W,s,m,src2[e],`${DH}.${e}`)}
 return files}

function gunTex(src,W,scale,Tg){const n=W*W,out=new Uint8ClampedArray(src),L=lumaOf(src,n),Lb=blurred(L,W,W,3);
 const m=maskOf(i=>src[i*4+2]-src[i*4]>5&&L[i]>95,n,W,W,2),mL=meanL(L,m);
 paint(out,m,W,W,(i,x,y,c)=>{const t=tl(Tg,x,y),k=cl(L[i]/(Lb[i]+1),.45,1.5)*Math.pow(cl(L[i]/mL,.5,1.2),.8);c[0]=Tg.d[t]*k;c[1]=Tg.d[t+1]*k;c[2]=Tg.d[t+2]*k});
 grade(out,1.2,.85,1.08);return out}
async function buildGuns(){const files={};
 if(has(MB+'.dd0')){await say('Main battery…');const o=decodeDXT1(F[MB+'.dd0']),f=gunTex(o.d,o.w,.4,await makeTile('gun_pattern.png',.4));
  files[MB+'.dd0']=makeDDS(f,o.w,1024,0,F[MB+'.dd0'],MB+'.dd0');
  const hs=F[MB+'.dds']||F[HULL+'.dds'];if(hs)files[MB+'.dds']=makeDDS(f,o.w,512,9,hs,MB+'.dds',F[MB+'.dds']?null:1)}
 for(const nme of[S1,S2])if(has(nme+'.dds')){await say(nme+'…');const o=decodeDXT1(F[nme+'.dds']),f=gunTex(o.d,o.w,.22,await makeTile('gun_pattern.png',.22));files[nme+'.dds']=makeDDS(f,o.w,512,9,F[nme+'.dds'],nme+'.dds')}
 return files}

// ---------- public API
const BUILTIN=BI;
async function buildSkin(files,options={},hooks={}){
 F={...files};H=hooks;O={...DEFAULTS,...options,targets:{...DEFAULTS.targets,...(options.targets||{})}};
 const out={};
 await loadBuiltins();
 if(O.targets.hull){if(has('hull_pattern.png'))Object.assign(out,await buildHull());else await say('Hull skipped: add hull_pattern.png',1)}
 if(O.targets.super&&has(DH+'.dd0')&&has('super_pattern.png'))Object.assign(out,await buildSuper());
 if(O.targets.guns&&has('gun_pattern.png'))Object.assign(out,await buildGuns());
 F={};return out}
async function packZip(out,JSZip){const z=new JSZip();
 for(const[n,d]of Object.entries(out)){const dir=n.startsWith('ISB')?DIRS.ship:n.startsWith('IGM')?DIRS.main:DIRS.sec;z.file(dir+n,d)}
 return z.generateAsync({type:'uint8array'})}
export{buildSkin,packZip,DEFAULTS,BUILTIN,DIRS,DECKPOLY,DECKS,decodeDXT1,encodeDXT1};
