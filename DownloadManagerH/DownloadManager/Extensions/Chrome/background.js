'use strict'; if (typeof importScripts === 'function') importScripts('bridge.js');
const api=typeof browser!=='undefined'?browser:chrome;
const menuId='dmh-review-link',groupMenuId='dmh-review-selection';
let pending=null,watching=false,reviewBusy=false;
async function badge(text){try{await api.action.setBadgeText({text});}catch{}}
async function setPending(values,source){
 const urls=cleanLinks(Array.isArray(values)?values:[values]);if(!urls.length)return null;
 const existing=await getPending();
 // Do not lose an uncertain handoff or permit a duplicate retry without a conscious dismissal.
 if(existing?.uncertain)return existing;
 pending={url:urls[0],urls,source,id:String(Date.now())+Math.random(),expiresAt:Date.now()+10*60*1000};
 if(api.storage.session)await api.storage.session.set({dmhPending:pending});
 await badge('1');return pending;
}
async function getPending(){
 if(api.storage.session){const s=await api.storage.session.get('dmhPending');pending=s.dmhPending||null;}
 if(!pending||pending.expiresAt<Date.now()){await clearPending();return null;}return pending;
}
async function clearPending(){pending=null;if(api.storage.session)await api.storage.session.remove('dmhPending');await badge('');}
async function markUncertain(candidate){
 // Keep the affected request as the sole pending record until the user checks the desktop and dismisses it.
 pending={...candidate,uncertain:true,expiresAt:Date.now()+10*60*1000};
 if(api.storage.session)await api.storage.session.set({dmhPending:pending});
 await badge('!');
}
function createMenu(){
 try{api.contextMenus.create({id:menuId,title:'باز کردن پنجرهٔ مدیر دانلود حامد',contexts:['link']});}catch{}
 try{api.contextMenus.create({id:groupMenuId,title:'بررسی گروهی پیوندهای انتخاب‌شده',contexts:['selection']});}catch{}
}
api.runtime.onInstalled.addListener(()=>{if(typeof browser!=='undefined')api.contextMenus.removeAll().then(createMenu);else api.contextMenus.removeAll(createMenu);});
async function connectionMode(){
 const {bridgeMode}=await api.storage.local.get('bridgeMode');
 return bridgeMode==='legacy'?'legacy':'native';
}
async function readStatus(mode){
 if(mode==='native')return nativeRequest(api,'status');
 const {token}=await api.storage.local.get('token');
 return request('status',token);
}
async function openNativeReview(candidate){
 if(!candidate)return {error:'پیوند معتبری پیدا نشد.'};
 if(candidate.uncertain)return {error:'نتیجهٔ درخواست قبلی نامشخص است. ابتدا پنجره یا صف مدیر دانلود را بررسی و پیشنهاد قبلی را کنار بگذارید.',unknown:true};
 if(reviewBusy)return {error:'یک پنجرهٔ بررسی دیگر در حال اجراست؛ پس از بستن آن دوباره بررسی کنید.'};
 reviewBusy=true;let sent=false;
 try{
  const mode=await connectionMode();
  // Automatic detection may only open the native transport; the legacy mode is always a conscious, manual choice.
  if(candidate.source==='download'&&mode!=='native')return {error:'اتصال جایگزین فقط برای ارسال دستی است.'};
  const status=await readStatus(mode);
  if(status.reviewDialog!==true||(candidate.urls.length>1&&status.reviewBatch!==true))throw new BridgeError('review-unavailable','این نسخهٔ مدیر دانلود پنجرهٔ بررسی مورد نیاز را پشتیبانی نمی‌کند.');
  let response;
  if(mode==='native'){
   sent=true;response=await nativeRequest(api,'review',candidate.urls);
  }else{
   const {token}=await api.storage.local.get('token');
   sent=true;response=await request('add',token,candidate.urls,true);
   if(response?.cancelled!==true&&!(response?.success===false&&response?.addedCount===0)&&!(response?.success===true&&Number.isInteger(response.addedCount)&&response.addedCount>=0))throw new BridgeError('bad-response','نتیجهٔ درخواست بررسی روشن نیست.');
  }
  const cancelled=response.cancelled===true||(mode==='legacy'&&response.success===false&&response.addedCount===0);
  const latest=await getPending();if(latest?.id===candidate.id)await clearPending();
  return {ok:true,cancelled,addedCount:response.addedCount||0,mode,handoffApproved:mode==='native'&&response.success===true&&response.handoffApproved===true};
 }catch(e){
  if(sent){
   await markUncertain(candidate);
   return {error:'نتیجهٔ درخواست بررسی نامشخص است. پیش از تلاش دوباره، پنجره و صف مدیر دانلود را بررسی کنید؛ ارسال جایگزین خودکار انجام نشد.',unknown:true};
  }
  const error=bridgeError(e);
  return {error:error.message,code:error.code};
 }finally{reviewBusy=false;}
}
async function selectedLinks(info,tab){
 let values=(info.selectionText||'').match(/https?:\/\/[^\s<>"']+/gi)||[];
 if(tab?.id&&!tab.incognito&&api.scripting&&await api.permissions.contains({permissions:['activeTab','scripting']})){
  try{
   const [{result}]=await api.scripting.executeScript({target:{tabId:tab.id},func:()=>{
    const selection=window.getSelection();if(!selection||selection.isCollapsed)return [];
    const links=new Set();
    for(const a of document.querySelectorAll('a[href]')){
     for(let i=0;i<selection.rangeCount;i++)if(selection.getRangeAt(i).intersectsNode(a)){links.add(a.href);break;}
     if(links.size>=50)break;
    }return [...links];
   }});
   values=[...values,...(result||[])];
  }catch{}
 }
 return cleanLinks(values);
}
api.contextMenus.onClicked.addListener(async(info,tab)=>{
 if(tab?.incognito)return;
 if(info.menuItemId===menuId&&info.linkUrl)
  await openNativeReview(await setPending(info.linkUrl,'context'));
 else if(info.menuItemId===groupMenuId){
  const urls=await selectedLinks(info,tab);
  if(urls.length)await openNativeReview(await setPending(urls,'context'));
 }
});
function autoReviewUrl(value){
 const [candidate]=cleanLinks([value]);if(!candidate)return null;
 const u=new URL(candidate);
 if(u.protocol!=='https:'||u.hash||!u.hostname.includes('.')||/^\d|:|(?:^|\.)(?:local|localhost|internal|lan|home)$/i.test(u.hostname))return null;
 const publicKeys=new Set(['download','file','filename','id','format','version','lang','quality','type']);
 if(u.search.length>512||[...u.searchParams].some(([k,v])=>!publicKeys.has(k.toLowerCase())||v.length>128))return null;
 return candidate;
}
// The handoff is tied to a single freshly-created, unchanged browser transfer.
async function completeConfirmedHandoff(item,response){
 if(response?.ok!==true||response.mode!=='native'||response.cancelled||response.addedCount!==1||response.handoffApproved!==true)return;
 if(!Number.isInteger(item.id)||!item.url||item.paused||item.state!=='in_progress'||!autoReviewUrl(item.url))return;
 try{
  const {watchDownloads,autoOpen,confirmedHandoff}=await api.storage.local.get(['watchDownloads','autoOpen','confirmedHandoff']);
  if(watchDownloads!==true||autoOpen!==true||confirmedHandoff!==true||await connectionMode()!=='native'||!await api.permissions.contains({permissions:['downloads','nativeMessaging']}))return;
  const rows=await api.downloads.search({id:item.id});
  const current=rows.length===1?rows[0]:null;
  if(!current||current.id!==item.id||current.url!==item.url||!autoReviewUrl(current.url)||current.incognito||current.paused!==false||current.state!=='in_progress'||(current.danger&&current.danger!=='safe')||current.endTime||current.error)return;
  // No erase, removeFile or pause: retain browser history and never interrupt an unaccepted transfer.
  await api.downloads.cancel(item.id);
 }catch{} // Browser transfer is left alone if inspection or cancellation fails.
}
async function onDownload(item){
 const {watchDownloads,autoOpen,confirmedHandoff}=await api.storage.local.get(['watchDownloads','autoOpen','confirmedHandoff']);
 if(watchDownloads!==true||item.incognito||item.byExtensionId===api.runtime.id)return;
 if(!(await api.permissions.contains({permissions:['downloads']})))return;
 const candidate=await setPending(item.url,'download');
 if(!candidate||candidate.uncertain||!autoOpen||!autoReviewUrl(item.url)||(item.danger&&item.danger!=='safe'))return;
 if(await connectionMode()!=='native'||!await api.permissions.contains({permissions:['nativeMessaging']}))return;
 const response=await openNativeReview(candidate);
 if(confirmedHandoff===true&&candidate.urls.length===1&&candidate.urls[0]===item.url)await completeConfirmedHandoff(item,response);
}
function observeDownloads(enable){
 if(!api.downloads?.onCreated)return;
 if(enable&&!api.downloads.onCreated.hasListener(onDownload))api.downloads.onCreated.addListener(onDownload);
 if(!enable&&api.downloads.onCreated.hasListener(onDownload))api.downloads.onCreated.removeListener(onDownload);
 watching=enable;
}
async function loadWatch(){
 const {watchDownloads}=await api.storage.local.get('watchDownloads');
 observeDownloads(watchDownloads===true&&await api.permissions.contains({permissions:['downloads']}));
}
api.permissions.onRemoved.addListener(async p=>{
 if(p.permissions?.includes('downloads')){observeDownloads(false);await api.storage.local.set({watchDownloads:false,autoOpen:false,confirmedHandoff:false});const c=await getPending();if(c?.source==='download'&&!c.uncertain)await clearPending();}
 if(p.permissions?.includes('nativeMessaging'))await api.storage.local.set({autoOpen:false,confirmedHandoff:false});
});
if(api.downloads?.onCreated)api.downloads.onCreated.addListener(onDownload);
loadWatch().catch(()=>{});
api.runtime.onMessage.addListener((message,sender,sendResponse)=>{
 if(sender.id!==api.runtime.id||!sender.url?.startsWith(api.runtime.getURL('')))return;
 (async()=>{
  if(message.type==='candidate')return {candidate:await getPending()};
  if(message.type==='clear'){await clearPending();return {ok:true};}
  if(message.type==='watch'){await loadWatch();return {watching};}
  if(message.type==='connection'){
   const mode=await connectionMode();
   try{const state=await readStatus(mode);return {ok:true,mode,status:state.status,reviewDialog:state.reviewDialog===true,reviewBatch:state.reviewBatch===true};}
   catch(e){const error=bridgeError(e);return {ok:false,mode,error:error.message,code:error.code};}
  }
  if(message.type==='open'){
   // An explicit click may hand off a previously detected candidate even in legacy mode.
   const candidate=await setPending(message.urls,'panel');
   if(!candidate)throw new BridgeError('bad-links','پیوند معتبری پیدا نشد.');
   const result=await openNativeReview(candidate);return {...result,remaining:!!(await getPending())};
  }
  throw new BridgeError('bad-action','عملیات ناشناخته است.');
 })().then(sendResponse,()=>sendResponse({error:'بررسی دانلود انجام نشد.'}));return true;
});
