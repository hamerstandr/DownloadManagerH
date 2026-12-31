'use strict';
const api=typeof browser!=='undefined'?browser:chrome;
const $=id=>document.getElementById(id);
const show=text=>{$('status').textContent=text;};
let candidate=null,busy=false;
async function run(action){
 if(busy)return;busy=true;const buttons=[...document.querySelectorAll('button')];buttons.forEach(b=>b.disabled=true);
 try{await action();}catch(e){show('ناموفق: '+(e?.message||'عملیات انجام نشد.'));}
 finally{busy=false;buttons.forEach(b=>b.disabled=false);await render().catch(()=>{});}
}
async function render(){
 const {candidate:item}=await api.runtime.sendMessage({type:'candidate'});candidate=item||null;
 $('candidate').hidden=!candidate;
 if(candidate){
  $('candidate-url').textContent=(candidate.urls||[candidate.url]).join('\n');
  $('candidate-note').textContent=candidate.uncertain?'نتیجهٔ درخواست قبلی نامشخص است. ابتدا پنجره و صف مدیر دانلود را بررسی کنید؛ ارسال دوباره خودکار نیست.':candidate.source==='download'?'مرورگر دانلودی را آغاز کرده است؛ در صورت تمایل آن را در مدیر دانلود بررسی کنید. دانلود مرورگر لغو نمی‌شود.':'پیوند انتخاب‌شده برای بررسی در پنجرهٔ مدیر دانلود آماده است.';
  $('use-candidate').disabled=busy||!!candidate.uncertain;
  $('dismiss').textContent=candidate.uncertain?'پس از بررسی صف، پیشنهاد را کنار بگذار':'نادیده گرفتن';
 }
 const state=await api.storage.local.get(['watchDownloads','autoOpen','bridgeMode','confirmedHandoff']);
 const nativeGranted=await api.permissions.contains({permissions:['nativeMessaging']});
 const mode=state.bridgeMode==='legacy'?'legacy':'native';
 $('connection-mode').textContent=mode==='legacy'?'روش انتخاب‌شده: اتصال محلی جایگزین':nativeGranted?'روش انتخاب‌شده: اتصال استاندارد بومی (مجوز داده شده)':'روش انتخاب‌شده: اتصال استاندارد بومی (نیازمند مجوز)';
 $('disconnect-native').hidden=!nativeGranted;
 $('watch').checked=state.watchDownloads===true&&await api.permissions.contains({permissions:['downloads']});
 $('auto-open').checked=state.autoOpen===true&&$('watch').checked&&nativeGranted&&mode==='native';
 $('auto-open').disabled=!$('watch').checked||!nativeGranted||mode!=='native';
 $('confirmed-handoff').checked=state.confirmedHandoff===true&&$('auto-open').checked;
 $('confirmed-handoff').disabled=!$('auto-open').checked;
 $('selection').checked=await api.permissions.contains({permissions:['activeTab','scripting']});
}
async function checkConnection(){
 const r=await api.runtime.sendMessage({type:'connection'});
 if(!r.ok)throw new Error(r.error||'اتصال برقرار نشد.');
 if(r.mode==='native'&&r.status==='ready'){show(r.reviewDialog&&r.reviewBatch?'رابط بومی آماده است؛ برنامه فعلاً بسته است و فقط هنگام درخواست بررسی باز خواهد شد.':'رابط بومی آماده است؛ برنامه بسته است و بررسی کامل پشتیبانی نمی‌شود.');return;}
 show(r.reviewDialog&&r.reviewBatch?'متصل به مدیر دانلود حامد؛ پنجرهٔ تکی و گروهی آماده است.':'اتصال برقرار است؛ نسخهٔ برنامه از بررسی تکی یا گروهی پشتیبانی کامل ندارد.');
}
$('connect-native').onclick=()=>run(async()=>{
 const granted=await api.permissions.contains({permissions:['nativeMessaging']})||await api.permissions.request({permissions:['nativeMessaging']});
 await api.storage.local.set({bridgeMode:'native'});
 if(!granted){await api.storage.local.set({autoOpen:false,confirmedHandoff:false});throw new Error('مجوز اتصال استاندارد داده نشد. هیچ پیوندی ارسال نشده است.');}
 await checkConnection();
});
$('disconnect-native').onclick=()=>run(async()=>{
 await api.permissions.remove({permissions:['nativeMessaging']});
 await api.storage.local.set({bridgeMode:'native',autoOpen:false,confirmedHandoff:false});show('مجوز اتصال بومی برداشته شد.');
});
$('use-legacy').onclick=()=>run(async()=>{
 await api.storage.local.set({bridgeMode:'legacy',autoOpen:false,confirmedHandoff:false});
 show('اتصال جایگزین فقط برای بررسی دستی انتخاب شد؛ کلید اتصال را وارد و اتصال را آزمون کنید.');
});
$('save').onclick=()=>run(async()=>{const token=$('token').value.trim();if(!token)throw new Error('کلید خالی است');await api.storage.local.set({token});$('token').value='';show('کلید فقط در حافظهٔ افزونه ذخیره شد؛ برای استفاده، اتصال جایگزین را انتخاب کنید.');});
$('forget').onclick=()=>run(async()=>{await api.storage.local.remove('token');show('کلید اتصال جایگزین حذف شد.');});
$('check').onclick=()=>run(checkConnection);
async function openReview(urls){
 const r=await api.runtime.sendMessage({type:'open',urls});
 if(r.error)throw new Error(r.error);
 if(!r.ok)throw new Error('نتیجهٔ بررسی دانلود روشن نیست؛ ابتدا برنامه را بررسی کنید.');
 if(r.cancelled){show('بررسی لغو شد؛ چیزی به صف دانلود افزوده نشد.');return false;}
 show('بررسی در مدیر دانلود انجام شد؛ '+(r.addedCount||0)+' پیوند به صف افزوده شد.');return true;
}
$('send').onclick=()=>run(async()=>{const urls=cleanLinks($('urls').value.split(/\r?\n/));if(!urls.length)throw new Error('پیوند معتبر وارد کنید');if(await openReview(urls))$('urls').value='';});
$('use-candidate').onclick=()=>run(async()=>{if(!candidate||candidate.uncertain)return;await openReview(candidate.urls||[candidate.url]);});
$('dismiss').onclick=()=>run(async()=>{if(candidate?.uncertain&&!confirm('آیا پنجره و صف مدیر دانلود را بررسی کرده‌اید؟ کنار گذاشتن پیشنهاد، دانلود مرورگر را لغو نمی‌کند.'))return;await api.runtime.sendMessage({type:'clear'});show('پیشنهاد کنار گذاشته شد.');});
$('watch').onchange=async()=>{
 const enable=$('watch').checked;
 try{const granted=enable?await api.permissions.request({permissions:['downloads']}):false;
  if(!enable)await api.permissions.remove({permissions:['downloads']});
  await api.storage.local.set(granted?{watchDownloads:true}:{watchDownloads:false,autoOpen:false,confirmedHandoff:false});
  await api.runtime.sendMessage({type:'watch'});
  if(!granted&&!candidate?.uncertain&&candidate?.source==='download')await api.runtime.sendMessage({type:'clear'});
  show(granted?'پیشنهاد دانلود فعال شد. دانلود مرورگر همچنان توسط خود مرورگر مدیریت می‌شود.':'پیشنهاد دانلود غیرفعال است.');
 }catch(e){show('ناموفق: '+e.message);}await render();
};
$('auto-open').onchange=async()=>{
 const state=await api.storage.local.get('bridgeMode');
 const enable=$('auto-open').checked&&state.bridgeMode!=='legacy'&&await api.permissions.contains({permissions:['downloads','nativeMessaging']});
 await api.storage.local.set(enable?{autoOpen:true}:{autoOpen:false,confirmedHandoff:false});
 show(enable?'پنجرهٔ بررسی بومی برای دانلودهای عمومی و امن باز می‌شود؛ دانلود مرورگر لغو نمی‌شود.':'باز شدن خودکار غیرفعال است.');await render();
};
$('confirmed-handoff').onchange=async()=>{
 const state=await api.storage.local.get(['bridgeMode','watchDownloads','autoOpen']);
 const enable=$('confirmed-handoff').checked&&state.bridgeMode!=='legacy'&&state.watchDownloads===true&&state.autoOpen===true&&await api.permissions.contains({permissions:['downloads','nativeMessaging']});
 await api.storage.local.set({confirmedHandoff:enable});
 show(enable?'انتقال تأییدشده فعال شد؛ فقط پس از پذیرش یک دانلود توسط برنامه، همان دانلود فعال مرورگر متوقف می‌شود.':'انتقال تأییدشده غیرفعال شد؛ دانلودهای مرورگر ادامه دارند.');await render();
};
$('selection').onchange=async()=>{
 try{const enable=$('selection').checked;const granted=enable?await api.permissions.request({permissions:['activeTab','scripting']}):false;
  if(!enable)await api.permissions.remove({permissions:['activeTab','scripting']});
  if(!granted)clearVideoDiscovery();
  show(granted?'دسترسی انتخابی زبانه فعال شد؛ افزونه را در زبانهٔ مورد نظر دوباره باز کنید.':'دسترسی انتخابی زبانه غیرفعال است.');
 }catch(e){show('ناموفق: '+e.message);}await render();
};
$('collect').onclick=()=>run(async()=>{
 if(!await api.permissions.contains({permissions:['activeTab','scripting']}))throw new Error('ابتدا دسترسی انتخاب پیوند را فعال کنید');
 const [tab]=await api.tabs.query({active:true,currentWindow:true});if(!tab?.id||tab.incognito)throw new Error('زبانهٔ معتبر پیدا نشد');
 const [{result}]=await api.scripting.executeScript({target:{tabId:tab.id},func:()=>{
  const selection=window.getSelection();if(!selection||selection.isCollapsed)return [];
  const result=new Set();for(const a of document.querySelectorAll('a[href]')){
   for(let i=0;i<selection.rangeCount;i++){if(selection.getRangeAt(i).intersectsNode(a)){result.add(a.href);break;}}
   if(result.size>=50)break;
  }return [...result];
 }});
 const urls=cleanLinks(result||[]);if(!urls.length)throw new Error('هیچ پیوندی در انتخاب شما پیدا نشد.');await openReview(urls);
});
function clearVideoDiscovery(){
 $('episode-options').hidden=true;$('episode-options').textContent='';
 $('video-result').textContent='';$('video-result').hidden=true;$('video-official').hidden=true;
 $('video-direct').hidden=true;$('video-links').value='';
}
function showYouTubeDiscovery(){
 $('video-result').hidden=false;
 $('video-result').textContent='زبانهٔ یوتیوب شناسایی شد. دریافت ویدیوهای خودتان از استودیو یا Takeout و مشاهدهٔ آفلاین مجاز در YouTube Premium انجام می‌شود.';
 $('video-official').hidden=false;
 show('بررسی زبانه انجام شد؛ هیچ پیوندی به برنامه ارسال نشد.');
}
$('detect-video').onclick=()=>run(async()=>{
 clearVideoDiscovery();
 if(!await api.permissions.contains({permissions:['activeTab','scripting']}))throw new Error('ابتدا در تنظیمات، دسترسی انتخابی زبانه را فعال کنید و افزونه را در زبانهٔ دلخواه دوباره باز کنید.');
 const [tab]=await api.tabs.query({active:true,currentWindow:true});
 if(!Number.isInteger(tab?.id)||tab.incognito||tab.pendingUrl)throw new Error('زبانهٔ معتبر و آماده پیدا نشد.');
 let origin=null;
 if(tab.url){
  let page;try{page=new URL(tab.url);}catch{throw new Error('نشانی زبانه معتبر نیست.');}
  if(!['http:','https:'].includes(page.protocol))throw new Error('فقط صفحات HTTP(S) قابل بررسی‌اند.');
  if(classifyYouTubeUrl(tab.url)){showYouTubeDiscovery();return;}
  origin=page.origin;
 }
 // Existing optional activeTab permission, one explicit top-frame inspection.
 const rows=await api.scripting.executeScript({target:{tabId:tab.id},func:inspectVisibleMedia});
 const result=rows?.length===1?rows[0].result:null;
 if(result?.supported!==true||(origin&&origin!==result.origin))throw new Error('صفحه تغییر کرده یا از بررسی پشتیبانی نمی‌کند؛ افزونه را دوباره باز کنید.');
 if(classifyYouTubeUrl(result.origin)){showYouTubeDiscovery();return;}
 if(result.provider==='telewebion'){
  const offers=officialOffers(result.offers,tab.url),box=$('episode-options');
  for(const [quality,url] of offers){
   const button=document.createElement('button');
   button.textContent='بررسی دانلود رسمی '+quality;
   button.onclick=()=>run(()=>openReview([url]));
   box.appendChild(button);
  }
  box.hidden=!offers.size;
  show(offers.size?'کیفیت را برای بررسی در مدیر دانلود انتخاب کنید.':'در صفحهٔ قسمت، «کیفیت دانلود» را باز کنید و دوباره بررسی کنید.');
  return;
 }
 const count=n=>Number.isSafeInteger(n)&&n>=0?Math.min(n,100):0;
 const videos=count(result.videos),audios=count(result.audios);
 const links=directVideoLinks(result.links,result.origin);
 $('video-result').hidden=false;
 $('video-result').textContent=videos||audios?'پخش‌کنندهٔ قابل‌مشاهده: '+videos+' ویدیو و '+audios+' صوت. شناسایی به معنی مجوز دریافت یا فایل قابل دانلود نیست.':'پخش‌کنندهٔ قابل‌مشاهده‌ای پیدا نشد.';
 if(links.length && result.origin==='https://www.namasha.com'){
  const box=$('episode-options');
  for(const url of links){
   const quality=/^\/videos\/dl\/\d+-(\d{3,4}p)\/[^/]+\.mp4$/i.exec(new URL(url).pathname);
   if(!quality)continue;
   const button=document.createElement('button');
   button.textContent='بررسی دانلود نماشا '+quality[1];
   button.onclick=()=>run(()=>openReview([url]));
   box.appendChild(button);
   box.hidden=false;
  }
 }
 if(links.length){$('video-direct').hidden=false;$('video-links').value=links.join('\n');}
 else $('video-result').textContent+=' پیوند صریح و مستقیم دریافت فایل ویدیویی پیدا نشد.';
 show('بررسی زبانه انجام شد؛ هیچ پیوندی به برنامه ارسال نشد.');
});
render().catch(e=>show('ناموفق: '+e.message));
