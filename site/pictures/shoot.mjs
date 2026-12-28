import { spawn } from 'node:child_process'; import { mkdtempSync, writeFileSync, mkdirSync, rmSync } from 'node:fs'; import { tmpdir } from 'node:os';
const here=import.meta.dirname, out=here+'/../build/frames', dir=mkdtempSync(tmpdir()+'/brave-gif-'), port=9900;
// Any browser based on Chromium. BROWSER is the path of its program.
const b=spawn(process.env.BROWSER??'/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',['--headless=new','--no-first-run','--allow-file-access-from-files',`--user-data-dir=${dir}`,`--remote-debugging-port=${port}`,'about:blank'],{stdio:'ignore'});
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
try{ let page; for(let i=0;i<40&&!page;i++){await sleep(250);page=await fetch(`http://127.0.0.1:${port}/json`).then(r=>r.json()).then(l=>l.find(t=>t.type==='page')).catch(()=>null)}
 const ws=new WebSocket(page.webSocketDebuggerUrl); await new Promise(r=>ws.onopen=r); let id=0; const w=new Map(); ws.onmessage=e=>{const m=JSON.parse(e.data); if(m.id) w.get(m.id)?.(m)};
 const send=(method,params={})=>new Promise(r=>{w.set(++id,r);ws.send(JSON.stringify({id,method,params}))});
 const ev=async x=>{const r=await send('Runtime.evaluate',{expression:x,awaitPromise:true,returnByValue:true}); if(r.result.exceptionDetails) throw new Error(JSON.stringify(r.result.exceptionDetails.exception)); return r.result.result.value};
 await send('Emulation.setDeviceMetricsOverride',{width:960,height:600,deviceScaleFactor:1,mobile:false}); await send('Page.navigate',{url:`file://${here}/${process.argv[2]??'index.html'}`}); await sleep(1200);
 const list=await ev('Object.fromEntries(Object.entries(GIFS).map(([k,v])=>[k,v.map(f=>f[3])]))'); rmSync(out,{recursive:true,force:true}); mkdirSync(out,{recursive:true}); writeFileSync(out+'/list.json',JSON.stringify(list));
 const sizes=await ev('window.SIZES??{}');
 for(const [n,d] of Object.entries(list)){ const [width,height]=sizes[n]??[960,600]; await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
  for(let i=0;i<d.length;i++){await ev(`show(${JSON.stringify(n)},${i}).then(()=>1)`); writeFileSync(`${out}/${n}-${i}.png`,Buffer.from((await send('Page.captureScreenshot')).result.data,'base64'))}}
}finally{b.kill()}
