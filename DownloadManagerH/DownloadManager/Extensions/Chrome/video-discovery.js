'use strict';
// Executed only by the explicit button in the extension popup, in the selected tab's
// top document. Do not fetch, inspect a player source, inspect requests, or access
// frames, cookies, credentials, streaming manifests or media contents.
function inspectVisibleMedia() {
 const providerHosts=['youtube.com','youtu.be','youtube-nocookie.com','googlevideo.com','ytimg.com','youtube.googleapis.com','youtubei.googleapis.com'];
 const isYouTube=hostname=>providerHosts.some(h=>hostname===h||hostname.endsWith('.'+h));
 const page=new URL(location.href);
 if(!['http:','https:'].includes(page.protocol))return {supported:false};
 const host=page.hostname.toLowerCase().replace(/\.$/,'');
 // YouTube recognition is URL metadata only. Never inspect DOM/player there.
 if(isYouTube(host))return {supported:true,origin:page.origin,provider:'youtube',kind:page.pathname==='/watch'?'watch':page.pathname.startsWith('/shorts/')?'shorts':page.pathname.startsWith('/live/')?'live':'page',videos:0,audios:0,links:[]};
 function visible(el){
  if(el.closest('[hidden],[aria-hidden="true"]'))return false;
  const r=el.getBoundingClientRect();
  if(r.width<=0||r.height<=0||r.right<=0||r.bottom<=0||r.left>=innerWidth||r.top>=innerHeight)return false;
  for(let node=el,depth=0;node&&depth<100;node=node.parentElement,depth++){
   const style=getComputedStyle(node);
   if(style.display==='none'||style.visibility!=='visible'||Number(style.opacity)<=0)return false;
  }
  return true;
 }
 function count(selector){let n=0,seen=0;for(const el of document.querySelectorAll(selector)){if(++seen>1000)break;if(visible(el)&&++n===100)break;}return n;}
 // Only explicit, visible, same-origin download links. Never read video/audio
 // src/currentSrc or source elements; no HLS, DASH, blob, signed or CDN URLs.
 // Telewebion publishes ordinary download anchors in the open quality menu.
 // Only return the episode's official routes. Never copy tracking or CDN parameters.
 if(page.origin==='https://telewebion.ir' && /^\/episode\/0x[a-f0-9]+$/i.test(page.pathname)){
  const episode=page.pathname.split('/')[2],offers=[];
  let examined=0;
  for(const a of document.querySelectorAll('a[href^="https://dl.telewebion.ir/"]')){
   if(++examined>100 || offers.length>=8)break;
   if(!visible(a))continue;
   const u=new URL(a.href);
   const m=/^\/[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}\/(0x[a-f0-9]+)\/(\d{3,4}p)\/$/i.exec(u.pathname);
   if(m && m[1]===episode && u.origin==='https://dl.telewebion.ir' && !u.username && !u.password)
    offers.push(u.origin+u.pathname);
  }
  return {supported:true,origin:page.origin,provider:'telewebion',offers};
 }
 const links=[];let seen=0;
 for(const a of document.querySelectorAll('a[download][href]')){
  if(++seen>1000||links.length>=20)break;
  if(!visible(a))continue;
  try{
   const u=new URL(a.href,page.href);
   if(u.protocol!=='https:'||u.origin!==page.origin||u.username||u.password||u.search||u.hash||u.port||isYouTube(u.hostname.toLowerCase().replace(/\.$/,'')))continue;
   if(!/\.(?:mp4|m4v|webm|mov|mkv|avi|wmv)$/i.test(u.pathname))continue;
   if(!links.includes(u.href))links.push(u.href);
  }catch{}
 }
 return {supported:true,origin:page.origin,provider:'ordinary',videos:count('video'),audios:count('audio[controls]'),links};
}
// Independently validate untrusted discovery data before displaying any direct URL.
// This does not resolve or fetch DNS, nor claim that the file is downloadable.
function directVideoLinks(values,origin){
 const allowed=new Set();
 let page;try{page=new URL(origin);}catch{return [];}
 if(page.protocol!=='https:'||page.port||page.username||page.password||page.pathname!=='/'||page.search||page.hash)return [];
 const host=page.hostname.toLowerCase().replace(/\.$/,'');
 if(!/^[a-z0-9-]+(?:\.[a-z0-9-]+)+$/i.test(host)||!/(?:\.[a-z]{2,63}|\.xn--[a-z0-9-]+)$/i.test(host)||/(?:^|\.)(?:localhost|local|internal|lan|home|test|invalid|onion)$/i.test(host))return [];
 const providers=['youtube.com','youtu.be','youtube-nocookie.com','googlevideo.com','ytimg.com','youtube.googleapis.com','youtubei.googleapis.com'];
 if(providers.some(h=>host===h||host.endsWith('.'+h)))return [];
 for(const text of Array.isArray(values)?values.slice(0,20):[]){
  if(typeof text!=='string'||text.length>4096)continue;
  try{
   const u=new URL(text);
   if(u.protocol!=='https:'||u.origin!==page.origin||u.username||u.password||u.search||u.hash||u.port)continue;
   const name=decodeURIComponent(u.pathname.split('/').pop());
   if(!name||name.length>200||/[<>:"/\\|?*\x00-\x1f\x7f]/.test(name)||!/\.(?:mp4|m4v|webm|mov|mkv|avi|wmv)$/i.test(name)||/^(?:con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)/i.test(name.split('.')[0].replace(/[ .]+$/,'')))continue;
   allowed.add(u.href);
  }catch{}
 }
 return [...allowed];
}
function officialOffers(values,tabUrl){
 const result=new Map();
 try{
  const tab=new URL(tabUrl);
  if(tab.origin!=='https://telewebion.ir'||!Array.isArray(values))return result;
  for(const value of values.slice(0,8)){
   const m=typeof value==='string' && /^https:\/\/dl\.telewebion\.ir\/[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}\/(0x[a-f0-9]+)\/(\d{3,4}p)\/$/i.exec(value);
   if(m && tab.pathname==='/episode/'+m[1])result.set(m[2],value);
  }
 }catch{}
 return result;
}

function classifyYouTubeUrl(value){
 try{
  const u=new URL(value);if(!['http:','https:'].includes(u.protocol))return false;
  const host=u.hostname.toLowerCase().replace(/\.$/,'');
  return ['youtube.com','youtu.be','youtube-nocookie.com','googlevideo.com','ytimg.com','youtube.googleapis.com','youtubei.googleapis.com'].some(h=>host===h||host.endsWith('.'+h));
 }catch{return false;}
}
if(typeof module!=='undefined')module.exports={officialOffers,inspectVisibleMedia,directVideoLinks,classifyYouTubeUrl};
