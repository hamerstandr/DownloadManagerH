const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const path = require('node:path');
for (const name of ['Chrome','Edge','Firefox']) {
    const dir = path.join(__dirname, '..', 'Extensions', name);
    test(name + ' panel and review protocol', async () => {
        const nodes = {};
        const document = {getElementById(id) {
            return nodes[id] ??= {value:'',classList:{toggle(_,flag){this.online=flag;}}};
        }};
        const requests=[];
        let status=200;
        const fetch = async (url, init) => {
            requests.push({url,...init});
            if (!status) throw Error();
            return {status,ok:status===200,text:async ()=>'DMH/1'};
        };
        const tab={id:1,url:'https://demo.example/file.zip'};
        const tabs={query:async()=>[tab],executeScript:async()=>[['https://demo.example/a.pdf']]};
        const api={tabs};
        if(name!=='Firefox') api.scripting={executeScript:async()=>[{result:['https://demo.example/a.pdf']}]};
        const context={document,fetch,AbortController,URL,Blob,setTimeout,clearTimeout,
            [name==='Firefox'?'browser':'chrome']:api};
        vm.runInNewContext(fs.readFileSync(path.join(dir,'panel.js'),'utf8'),context);
        await nodes.state.onclick();
        assert.equal(nodes.state.classList.online,true);
        await nodes.tab.onclick();
        await nodes.scan.onclick();
        nodes.urls.value+='\n'+tab.url;
        nodes.urls.oninput();
        await nodes.send.onclick();
        const last=requests.at(-1);
        assert.equal(last.url,'http://127.0.0.1:19091/dmh/review');
        assert.equal(last.headers['X-DMH'],'1');
        assert.deepEqual(JSON.parse(last.body),[tab.url,'https://demo.example/a.pdf']);
        status=409;
        await nodes.send.onclick();
        assert.match(nodes.note.textContent,/قبلی/);
        for(const value of ['javascript:alert(1)','https://user:pass@demo.example/',Array.from({length:101},(_,i)=>tab.url+i).join('\n')]) {
            nodes.urls.value=value;
            nodes.urls.oninput();
            assert(nodes.send.disabled);
        }
        nodes.clear.onclick();
        assert.equal(nodes.urls.value,'');
        status=0;
        await nodes.state.onclick();
        assert.equal(nodes.state.classList.online,false);
    });
}
