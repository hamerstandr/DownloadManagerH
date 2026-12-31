'use strict';
const ORIGIN='http://127.0.0.1:24680';
const NATIVE_HOST='ir.hamed.downloadmanager';
class BridgeError extends Error{constructor(code,message){super(message);this.name='BridgeError';this.code=code;}}
function cleanLinks(values) {
 const links=new Set();
 if(!Array.isArray(values))return [];
 for(const entry of values){
  try{const u=new URL(String(entry).trim());if(!['http:','https:'].includes(u.protocol)||u.username||u.password||u.href.length>4096)continue;links.add(u.href);}catch{}
  if(links.size>=50)break;
 }
 return [...links];
}
function bridgeError(e){
 if(e instanceof BridgeError)return e;
 const message=String(e?.message||'');
 if(/not found|not registered|unknown native|no such native/i.test(message)&&!/forbidden|denied/i.test(message))return new BridgeError('not-registered','برنامهٔ رابط بومی مدیر دانلود ثبت نشده است؛ نصب استاندارد برنامه را بررسی کنید.');
 if(/forbidden|denied|permission|not allowed|access is denied/i.test(message))return new BridgeError('permission','اجازهٔ ارتباط بومی داده نشده یا برای این مرورگر معتبر نیست.');
 return new BridgeError('native-unavailable','ارتباط با مدیر دانلود برقرار نشد؛ وضعیت برنامه و نصب رابط بومی را بررسی کنید.');
}
async function nativeRequest(api,action,urls=[],promiseApi=typeof browser!=='undefined'){
 if(action!=='status'&&action!=='review')throw new BridgeError('bad-action','درخواست نامعتبر است.');
 if(!await api.permissions.contains({permissions:['nativeMessaging']}))throw new BridgeError('permission','ابتدا اجازهٔ اتصال بومی را در افزونه فعال کنید.');
 if(typeof api.runtime.sendNativeMessage!=='function')throw new BridgeError('not-registered','ارتباط بومی در این مرورگر در دسترس نیست.');
 const links=action==='review'?cleanLinks(urls):[];
 if(action==='review'&&!links.length)throw new BridgeError('bad-links','هیچ پیوند معتبر HTTP(S) پیدا نشد.');
 const payload={version:1,action,urls:links};
 let data;
 try{
  if(promiseApi)data=await api.runtime.sendNativeMessage(NATIVE_HOST,payload);
  else data=await new Promise((resolve,reject)=>api.runtime.sendNativeMessage(NATIVE_HOST,payload,response=>{
   const error=api.runtime.lastError;if(error)reject(new Error(error.message));else resolve(response);
  }));
 }catch(e){throw bridgeError(e);}
 if(!data||typeof data!=='object'||Array.isArray(data))throw new BridgeError('bad-response','پاسخ رابط بومی نامعتبر است.');
 if(data.error)throw new BridgeError('host-rejected','رابط بومی درخواست را نپذیرفت؛ وضعیت برنامه را بررسی کنید.');
 if(action==='status'&&!['running','ready'].includes(data.status))throw new BridgeError('native-unavailable','مدیر دانلود آمادهٔ اتصال نیست.');
 if(action==='review'&&data.cancelled!==true&&(data.success!==true||!Number.isInteger(data.addedCount)||data.addedCount<0||data.addedCount>links.length))throw new BridgeError('bad-response','نتیجهٔ درخواست بررسی روشن نیست.');
 return data;
}
async function request(path,token,urls,review=false){
 if(!token || typeof token!=='string')throw new BridgeError('key-required','کلید اتصال جایگزین را از مدیر دانلود دریافت کنید.');
 if(path!=='status'&&path!=='add')throw new BridgeError('bad-action','درخواست نامعتبر است.');
 const body=path==='add'?JSON.stringify({links:cleanLinks(urls).map(url=>({url})),type:review?'review':'manual',extensionVersion:'3.4.0'}):undefined;
 if(body&&JSON.parse(body).links.length===0)throw new BridgeError('bad-links','هیچ پیوند معتبر HTTP(S) پیدا نشد.');
 const controller=new AbortController(),timer=setTimeout(()=>controller.abort(),90000);
 try{
  const res=await fetch(ORIGIN+'/'+path+'/',{method:body?'POST':'GET',headers:{'X-DMH-Api-Token':token,...(body?{'Content-Type':'application/json'}:{})},body,redirect:'error',credentials:'omit',cache:'no-store',signal:controller.signal});
  if(!res.ok)throw new BridgeError('local-http','پاسخ اتصال جایگزین: '+res.status);
  const data=await res.json();
  if(path==='add'&&!review&&(!data.success||!(data.addedCount>0)))throw new BridgeError('queue-rejected','درخواست به صف دانلود افزوده نشد.');
  if(path==='status'&&data.status!=='running')throw new BridgeError('local-unavailable','اتصال جایگزین به مدیر دانلود برقرار نیست.');
  return data;
 }finally{clearTimeout(timer);}
}
if(typeof module!=='undefined')module.exports={cleanLinks,request,nativeRequest,bridgeError,NATIVE_HOST,BridgeError};
