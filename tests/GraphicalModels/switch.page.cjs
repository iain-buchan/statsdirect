'use strict';
// The Graphical models editor page in a real browser, with a mock host in place of StatsDirect.
// Needs a Playwright package and the installed Microsoft Edge:
//   STATSDIRECT_PLAYWRIGHT_PATH=<folder of playwright-core> node switch.page.cjs
// Without the variable the checks are skipped, as in Learning/authored-build.test.mjs.
if(!process.env.STATSDIRECT_PLAYWRIGHT_PATH){console.log('SKIP Graphical models page checks (switching): STATSDIRECT_PLAYWRIGHT_PATH names no Playwright package');process.exit(0)}
// The mock host owns a separate library. Each message is cloned to match WebView2.
const {chromium}=require(process.env.STATSDIRECT_PLAYWRIGHT_PATH);
const {readFileSync}=require('node:fs');
const {join}=require('node:path');
const assert=require('node:assert/strict');
const source=name=>readFileSync(join(__dirname,'../../StatsDirectUI/GraphicalModels',name),'utf8');
const first='a'.repeat(32),second='b'.repeat(32);
function model(id,file){
    const diagram=JSON.parse(readFileSync(join(__dirname,'fixtures/exchange',file),'utf8'));
    return {id,diagram,verified:diagram.nodes.filter(n=>n.link).map(n=>n.id)};
}
const original=[model(first,'mac-return.json'),model(second,'mac-origin.json')];
const ctx={type:'context',workbook:'Coaching study.xlsx',bookId:'book',revision:'one',
    sheets:['Study'],sheet:'Study',row:1,first:'A',last:'E',canEmbed:true,embedError:'',
    library:{active:first,models:original}};
const host='<script>window.ctx='+JSON.stringify(ctx)+';'+`
    window.sent=[];
    window.reply=m=>window.receive({data:structuredClone(m)});
    window.chrome.webview={
        addEventListener:(_,fn)=>window.receive=fn,
        postMessage:m=>{
            window.sent.push(structuredClone(m));
            if(m.type==='ready'||m.type==='refresh')window.reply(window.ctx);
            if(m.type==='activate')window.ctx.library.active=m.id;
        }
    };
`+'</script>';
const html=source('editor.html')
    .replace('<!--STYLE-->',()=>'<style>'+source('editor.css')+'</style>')
    .replace('<!--GRAPH-->',()=>'<script>'+source('graph.js')+'</script>')
    .replace('<!--EDITOR-->',()=>host+'<script>'+source('editor.js')+'</script>');

(async()=>{
    const browser=await chromium.launch({channel:'msedge',
        headless:true,args:['--no-first-run','--disable-background-networking']});
    try {
        const page=await browser.newPage({viewport:{width:1330,height:820},offline:true});
        page.setDefaultTimeout(3000);
        const errors=[];
        page.on('pageerror',e=>errors.push(e.message));
        const q=selector=>page.locator(selector);
        const pick=id=>q('#modelPick').selectOption(id);
        const click=s=>q(s).click();
        const calls=kind=>page.evaluate(k=>window.sent.filter(m=>m.type===k),kind);
        const library=()=>page.evaluate(()=>window.ctx.library);
        const rename=async title=>{await q('#title').fill(title);await q('#title').press('Tab')};
        let checks=0;
        function check(value,label){
            assert.ok(value,label);
            ++checks;
            console.log('PASS '+label);
        }
        async function view(id,title,dirty,label){
            const state=await page.evaluate(()=>{
                const get=s=>document.querySelector(s);
                return {id:get('#modelPick').value,title:get('#title').value,open:get('#confirm').open,
                    changed:window.sent.filter(m=>m.type==='dirty').at(-1)?.value??false,
                    busy:get('#modelPick').disabled,shownDirty:get('#subtitle').textContent.includes('Unsaved'),
                    linked:[...document.querySelectorAll('#savedLinks button')].map(b=>[b.title,b.classList.contains('unresolved')]),
                    hasUnmeasured:get('#map').textContent.includes('Motivation')};
            });
            assert.deepEqual({id:state.id,title:state.title,open:state.open,changed:state.changed},
                {id,title,open:false,changed:dirty},label);
            assert.equal(state.hasUnmeasured,id===second,label);
            if(!state.busy)assert.equal(state.shownDirty,dirty,label+' dirty indicator');
            assert.equal(state.linked.length,5,label);
            for(const [i,[tip,unresolved]] of state.linked.entries()){
                assert.ok(!unresolved&&tip.includes('Study!'+'ABCDE'[i]+'1')&&tip.includes(original[0].diagram.nodes[i].link.heading),tip);
            }
            check(true,label+' and all five links');
        }
        async function update(sourceId,destination,title){
            const before=(await calls('update')).length;
            await pick(destination);
            await click('#updateSwitch');
            const sent=await calls('update');
            assert.equal(sent.length,before+1,'one update per click');
            const m=sent.at(-1);
            assert.equal(m.id,sourceId,'request updates the diagram being left');
            assert.equal(m.targetId,destination,'destination carried independently of current diagram');
            assert.equal(m.bookId,ctx.bookId);
            assert.equal(JSON.parse(m.data).title,title);
            assert.deepEqual(m.verified,original.find(a=>a.id===sourceId).verified);
            check(await q('#modelPick').isDisabled() && await q('#modelPick').inputValue()===sourceId,'pending update keeps the current diagram selected');
            return m;
        }
        async function acknowledge(m,reorder=false){
            await page.evaluate(([m,reorder])=>{
                const entry=window.ctx.library.models.find(a=>a.id===m.id);
                entry.diagram=JSON.parse(m.data);
                entry.verified=m.verified;
                if(reorder)window.ctx.library.models.reverse();
                window.ctx.library.active=m.id;
                window.ctx.revision+='-next';
                window.reply({...window.ctx,type:'updated',id:m.id});
            },[m,reorder]);
        }
        await page.setContent(html);
        const a=original[0].diagram.title,b=original[1].diagram.title;
        await view(first,a,false,'initial model');
        check(!await page.getByRole('button',{name:/open diagram/i,exact:true}).count(),'no redundant Open diagram control');
        await q('#modelPick').focus();
        await page.keyboard.press('ArrowDown');
        await view(second,b,false,'keyboard opens second diagram immediately');
        await page.keyboard.press('ArrowUp');
        await view(first,a,false,'keyboard returns without losing focus');
        await pick(second);
        await click('#refresh');
        await view(second,b,false,'refresh preserves visible diagram');
        await pick(first);
        await rename('Unfinished');
        await q('#modelPick').dispatchEvent('change');
        await view(first,'Unfinished',true,'reselecting current edited model is harmless');
        await q('#modelPick').focus();
        await page.keyboard.press('ArrowDown');
        check(await q('#confirm').isVisible(),'keyboard switch prompts for edited diagram');
        const choices=await q('#confirm button:visible').allTextContents();
        assert.deepEqual(choices.map(x=>x.trim()).sort(),['Cancel','Discard','Update in workbook'].sort());
        check(await q('#modelPick').inputValue()===first,'prompt restores selector to displayed diagram');
        await page.keyboard.press('Escape');
        await view(first,'Unfinished',true,'Escape keeps current edit');
        await pick(second);
        await page.keyboard.press('Enter');
        await view(first,'Unfinished',true,'Enter defaults to Cancel');
        await pick(second);
        await click('#confirm button[value=cancel]');
        await view(first,'Unfinished',true,'Cancel keeps current edit');
        await click('#undo');
        await view(first,a,false,'Cancel retains undo history');
        await click('#redo');
        await view(first,'Unfinished',true,'Cancel retains redo history');
        await pick(second);
        await click('#yes');
        await view(second,b,false,'Discard opens requested diagram');
        await pick(first);
        await view(first,a,false,'Discard leaves stored model untouched');
        assert.deepEqual((await library()).models,original);
        check(!(await calls('embed')).length&&!(await calls('update')).length,'no write during clean switches, cancellation or discard');
        await rename('Keep on error');
        await update(first,second,'Keep on error');
        if(await q('#title').evaluate(e=>!!e.closest('[inert]'))){
            await q('#title').evaluate(e=>e.focus());
            await page.keyboard.type('Accidental typing');
            await page.keyboard.press('Control+z');
            await page.keyboard.press('ArrowDown');
            check(!await q('#title').evaluate(e=>document.activeElement===e),'pending update blocks focus and real keystrokes');
            await view(first,'Keep on error',true,'keystrokes during pending update cannot mutate or switch diagrams');
        }
        await page.evaluate(()=>window.reply({type:'error',message:'Synthetic write failure'}));
        await view(first,'Keep on error',true,'failed update retains edits and selection');
        await q('#title').focus();
        check(await q('#title').evaluate(e=>document.activeElement===e),'failed update makes the title editable again');
        check(await q('#modelPick').isEnabled() && (await q('#activity').textContent()).includes('Synthetic write failure'),'failed update releases selector and reports error');
        await click('#undo');
        await view(first,a,false,'undo available after error');
        await click('#redo');
        await click('#refresh');
        await view(first,'Keep on error',true,'refresh preserves draft after update error');
        await pick(second);
        const count=(await calls('update')).length;
        await page.evaluate(()=>{window.ctx.revision='stale-revision';window.reply(window.ctx)});
        await click('#updateSwitch');
        await view(first,'Keep on error',true,'revision change during prompt preserves editor');
        check((await calls('update')).length===count,'stale prompt cannot update a changed workbook');
        for(const [label,fields] of [['unconfirmed source',{id:second}],['reported failure',{id:first,message:'Update refused'}],['missing source',{id:first,library:{active:second,models:[original[1]]}}]]){
            await update(first,second,'Keep on error');
            await page.evaluate(fields=>window.reply({...window.ctx,type:'updated',...fields}),fields);
            await view(first,'Keep on error',true,label+' keeps the source draft');
            check(await q('#modelPick').isEnabled()&&await q('#activity').getAttribute('data-tone')==='error',label+' reports the error and allows retry');
        }
        const saved=await update(first,second,'Keep on error');
        await acknowledge(saved,true);
        await view(second,b,false,'successful update opens requested diagram');
        await click('#refresh');
        await view(second,b,false,'refresh keeps updated destination active');
        const after=await library();
        assert.deepEqual(after.models[0],original[1]);
        assert.deepEqual(after.models[1].diagram,{...original[0].diagram,title:'Keep on error'});
        check(after.active===second,'only the source model changed and destination was found by ID after reordering');
        await pick(first);
        await view(first,'Keep on error',false,'updated source returns intact');
        await pick(second);
        await rename('Second pending');
        const slow=await update(second,first,'Second pending');
        if(await q('#title').isEditable()&&!await q('#title').evaluate(e=>!!e.closest('[inert]'))){
            await rename('Newer edits');
            await acknowledge(slow);
            await view(second,'Newer edits',true,'late acknowledgement cannot discard newer edits');
            await click('#undo');
            await view(second,'Second pending',false,'late acknowledgement retains undo and correct checkpoint');
        } else {
            await acknowledge(slow);
            await view(first,'Keep on error',false,'editor prevents further edits during an update');
        }
        await pick(second);
        await rename('Title at submission');
        const inFlight=await update(second,first,'Title at submission');
        if(await q('#title').isEditable()&&!await q('#title').evaluate(e=>!!e.closest('[inert]'))){
            await q('#title').fill('Typing while waiting');
            await acknowledge(inFlight);
            await q('#title').press('Tab');
            await view(second,'Typing while waiting',true,'uncommitted typing during update still belongs to source');
            await click('#undo');
            await view(second,'Title at submission',false,'undo after typing during update restores the source');
        }else{
            await acknowledge(inFlight);
            await view(first,'Keep on error',false,'uncommitted typing blocked while update is pending');
        }
        await pick(second);
        await click('#savedLinks button:nth-child(3)');
        await rename('Practice pending');
        const typingLabel=await update(second,first,'Practice pending');
        if(await q('#label').isEditable()&&!await q('#label').evaluate(e=>!!e.closest('[inert]'))){
            await q('#label').fill('Revised practice');
            await acknowledge(typingLabel);
            await q('#label').press('Tab');
            await view(second,'Practice pending',true,'typing into Practice while awaiting update stays with its original model');
            check((await q('#map').textContent()).includes('Revised practice'),'pending variable edit remains visible');
            await click('#undo');
            await view(second,'Practice pending',false,'undo restores original Practice variable');
        }else{
            await acknowledge(typingLabel);
            await view(first,'Keep on error',false,'uncommitted label typing blocked during update');
        }
        check(!(await calls('headers')).length&&!(await calls('embed')).length,'switches never request worksheet data or a separate workbook save');
        assert.deepEqual(errors,[]);
        check(true,'no editor script errors');
        console.log('PASS diagram switching checks = '+checks);
    } finally {await browser.close()}
})().catch(e=>{console.error(e.stack?.slice(0,1400));process.exitCode=1});
