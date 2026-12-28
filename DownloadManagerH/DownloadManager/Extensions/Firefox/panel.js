'use strict';
const api = globalThis.browser || chrome;
const el = id => document.getElementById(id);
const input = el('urls');
const note = message => { el('note').textContent = message; };
function links() {
    return [...new Set(input.value.split(/\r?\n/).map(x => x.trim()).filter(Boolean))];
}
function valid(value) {
    try {
        const url = new URL(value);
        return /^https?:\/\//i.test(value) && !url.username && !url.password && !/\s/.test(value);
    } catch { return false; }
}
function refresh() {
    const list = links();
    el('count').textContent = list.length.toLocaleString('fa-IR') + ' لینک یکتا';
    el('send').disabled = !list.length || list.length > 100 || !list.every(valid);
    if (list.length > 100) note('حداکثر ۱۰۰ لینک در هر نوبت');
    else if (!list.every(valid)) note('فقط لینک کامل HTTP یا HTTPS بدون اطلاعات ورود مجاز است.');
    else note('هر لینک را در یک خط وارد کنید.');
}
async function request(path, data) {
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), 3500);
    try {
        const response = await fetch('http://127.0.0.1:19091/dmh/' + path, {
            method:'POST', headers:{'Content-Type':'application/json','X-DMH':'1'},
            body:JSON.stringify(data), signal:controller.signal, redirect:'error', credentials:'omit'
        });
        if (response.status === 409) return 'busy';
        if (!response.ok || await response.text() !== 'DMH/1') throw Error();
        return 'ok';
    } finally { clearTimeout(timer); }
}
async function check() {
    let online = false;
    try { online = await request('status', []) === 'ok'; } catch {}
    el('state').classList.toggle('online', online);
    el('state').textContent = online ? 'متصل' : 'اتصال دوباره';
    if (!online) note('برنامه ویندوز را باز کنید و اتصال را دوباره بررسی کنید.');
}
async function collect(scan) {
    try {
        const [tab] = await api.tabs.query({active:true,currentWindow:true});
        if (!valid(tab.url)) throw Error();
        let found = [tab.url];
        if (scan) {
            const extract = () => [...new Set(Array.from(document.links, a => a.href)
                .filter(s => /\.(zip|rar|7z|exe|msi|iso|apk|pdf|epub|mp4|mp3|webm|mkv|tar|gz)([?#]|$)/i.test(s)))];
            found = api.scripting
                ? (await api.scripting.executeScript({target:{tabId:tab.id},func:extract}))[0].result
                : (await api.tabs.executeScript(tab.id,{code:'(' + extract.toString() + ')()'}))[0];
        }
        const all = [...new Set([...links(),...found.filter(valid)])];
        input.value = all.join('\n');
        refresh();
        if (!found.length) note('لینک مستقیم فایل در صفحه پیدا نشد.');
    } catch { note('این صفحه در دسترس افزونه نیست. لینک را دستی وارد کنید.'); }
}
input.oninput = refresh;
el('tab').onclick = () => collect(false);
el('scan').onclick = () => collect(true);
el('clear').onclick = () => { input.value = ''; refresh(); };
el('settings').onclick = () => api.runtime.openOptionsPage();
el('state').onclick = check;
el('send').onclick = async () => {
    const list = links();
    if (!list.length || list.length > 100 || !list.every(valid)) return;
    if (new Blob([JSON.stringify(list)]).size > 65536) return note('حجم لینک‌ها زیاد است. در چند نوبت بفرستید.');
    el('send').disabled = true;
    try {
        const result = await request('review', list);
        note(result === 'busy' ? 'ابتدا پنجره قبلی را در برنامه ببندید.' : 'در برنامه ویندوز لینک‌ها را بررسی و تأیید کنید.');
    } catch { note('ارسال تأیید نشد. پنجره برنامه را بررسی کنید.'); }
    finally { el('send').disabled = false; }
};
refresh();
check();
