'use strict';
(() => {
const $ = id => document.getElementById(id);
const bridge = window.chrome.webview, G = window.SDGraph;
const post = (type,fields={}) => bridge.postMessage({type,...fields});
const NS = 'http://www.w3.org/2000/svg';
const MAX=80, maxArrows=400, width=160, height=62;
function svg(parent,tag,attrs={},text){
    const el=document.createElementNS(NS,tag);
    for(const [key,v] of Object.entries(attrs))el.setAttribute(key,v);
    if(text!=null)el.textContent=text;
    parent.append(el);
    return el;
}
function el(parent,tag,text,cls){
    const e=document.createElement(tag);
    if(text!=null)e.textContent=text;
    if(cls)e.className=cls;
    parent.append(e);
    return e;
}
function button(parent,text,on,cls=''){
    const b=el(parent,'button',text,cls);b.type='button';b.onclick=on;return b;
}
function fill(id,options,selected,placeholder){
    const s=$(id);
    s.replaceChildren();
    if(placeholder)s.add(new Option(placeholder,''));
    for(const [k,v] of options)s.add(new Option(v,k));
    if([...s.options].some(o=>o.value===selected))s.value=selected;
    s.disabled=!options.length;
}
function status(msg='',tone=''){
    $('activity').textContent=msg;
    $('activity').dataset.tone=tone;
}
function ask(title,description,action,onYes,onUpdate=null){
    const dlg=$('confirm');
    if(dlg.open)return;
    $('ask').textContent=title;$('explain').textContent=description;$('yes').textContent=action;
    $('updateSwitch').hidden=!onUpdate;
    $('yes').classList.toggle('primary',!onUpdate);
    dlg.returnValue='cancel';
    // A queued close event can belong to an earlier prompt dismissed with Esc.
    // Commit only the current form submission, before switching documents.
    dlg.querySelector('form').onsubmit=e=>{
        e.preventDefault();
        if(!dlg.open)return;
        const run=e.submitter===$('yes')?onYes:e.submitter===$('updateSwitch')?onUpdate:null;
        dlg.close(run?e.submitter.value:'cancel');
        if(run)run();
    };
    dlg.showModal();
}
function makeNode(id,label,x,y){
    return {id,label,x,y,group:'',time:null,pin:false,hidden:false,link:null};
}
function empty(){
    return {format:'StatsDirect-DAG',version:1,title:'Untitled diagram',nodes:[],edges:[],exposure:'',outcome:'',adjust:[],groups:true};
}
function demo(){
    const d=empty();
    d.title='Coaching and exam scores';
    d.nodes=[['A','Prior score',0,-142,'Baseline'],['B','Coaching',-232,0,'Study'],['C','Practice',0,0,'Study'],['D','Exam score',232,0,'Study'],['E','Survey reply',0,142,'Follow-up']].map(([id,name,x,y,group],i)=>({...makeNode(id,name,x,y),group,time:i+1}));
    d.edges=['AB','AD','BC','CD','BE','DE'].map(e=>[...e]);
    d.exposure='B';d.outcome='D';d.adjust=['A'];
    return d;
}
let doc=empty(), checkpoint=JSON.stringify(doc), pendingSave='', undo=[],redo=[];
let selected='', editing=false, connecting=false, start='', cycle=null, highlighted=[], drag=null, pan={x:0,y:0},scale=1,autoFit=true;
let context=null, tray=[],verified=new Set(),reading=false,refreshing=false;
let origin=null, pendingEmbed=null, lastBook='', documentNumber=0, draftToken=0, reporting=false;
const node=id=>doc.nodes.find(n=>n.id===id), ids=()=>doc.nodes.map(n=>n.id);
const edge=(u,v)=>doc.edges.some(([a,b])=>a===u&&b===v);
const role=n=>n.hidden?'u':n.id===doc.exposure?'x':n.id===doc.outcome?'y':'other';
// A JSON binding alone is a portable description. Only the workbook host can
// confirm which of its saved references still point to the intended columns.
// Compare canonical Unicode equivalents without changing the original spelling.
const locationKey=l=>JSON.stringify([l.workbook.normalize('NFC'),l.sheet.normalize('NFC'),l.row,l.column]);
const key=l=>JSON.stringify([locationKey(l),l.heading.normalize('NFC')]);
const bounded=(s,max)=>s.slice(0,max).replace(/[\uD800-\uDBFF]$/,'');
const limit=v=>Math.max(-50000,Math.min(50000,Math.round(v)));
const validColumn=c=>typeof c==='string'&&/^[A-Z]{1,3}$/.test(c)&&(c.length<3||c<='XFD');
const address=l=>l.sheet+'!'+l.column+(l.row||'');
const binding=n=>JSON.stringify([n.id,key(n.link)]);
const needsReview=n=>n.link&&!verified.has(binding(n));
const name=id=>{
    const n=node(id);
    if(!n)return '';
    if(!doc.nodes.some(m=>m!==n&&m.label===n.label))return n.label;
    return n.label+' ('+(n.link?address(n.link):n.id)+')';
};
const pathText=p=>p.map((id,i)=>(i?(edge(p[i-1],id)?' → ':' ← '):'')+name(id)).join('');
const labels=s=>s.map(name).join(' + ');
function normalise(){
    for(const k of ['exposure','outcome'])if(!node(doc[k])||node(doc[k]).hidden)doc[k]='';
    doc.adjust=doc.adjust.filter(id=>node(id)&&role(node(id))==='other');
    if(!node(selected))selected='';
}
function remember(stack,s){
    stack.push(s);if(stack.length>70)stack.shift();
}
const changed=()=>JSON.stringify(doc)!==checkpoint;
const confirmedNodes=()=>doc.nodes.filter(n=>n.link&&!needsReview(n)).map(n=>n.id);
function dirty(){
    const value=changed(),attached=value&&localModel();
    // Only a diagram already attached to this exact workbook participates in
    // File > Save. An imported JSON file or a new draft needs an explicit opt-in.
    post('dirty',{value,token:++draftToken,...(attached?{bookId:context.bookId,revision:context.revision,id:origin.id,
        data:JSON.stringify(doc),verified:confirmedNodes()}:{})});
    renderStorage();
}
function mutate(change,fit=false,from=null){
    const before=from??JSON.stringify(doc);
    change();normalise();
    if(before!==JSON.stringify(doc)){remember(undo,before);redo=[]}
    cycle=null;highlighted=[];start='';status();
    if(fit)resetView();
    render();dirty();
}
function history(src,dest){
    if(!src.length)return;
    remember(dest,JSON.stringify(doc));doc=JSON.parse(src.pop());
    normalise();clearTool();status();resetView();render();dirty();
}
function clearTool(){cycle=null;highlighted=[];start='';connecting=false;drag=null}
function load(d,entry=null){
    documentNumber++;
    origin=entry?{bookId:context.bookId,id:entry.id,workbook:context.workbook}:null;
    doc=d;checkpoint=JSON.stringify(d);
    if(entry)confirmAnchors(entry,d);
    selected='';editing=false;undo=[];redo=[];clearTool();resetView();status();
    $('from').replaceChildren();$('to').replaceChildren();
    render();dirty();
}
function replace(onYes){
    if(pendingEmbed)return;
    if(!changed())onYes();
    else ask('Discard unsaved changes?','Save the diagram first if you want to keep your edits.','Discard',onYes);
}
const available=()=>context?.library?.models||[];
const stored=id=>available().find(m=>m.id===id);
const localModel=()=>origin&&origin.bookId===context?.bookId?stored(origin.id):null;
// A box that merely kept the caret when the user went to a workbook is not work in hand: what was typed in it has been taken by then.
const working=()=>changed()||drag||$('confirm').open||$('name').value.trim()||(document.hasFocus()&&document.activeElement?.matches('#title,#label,#group,#time'));
function renderStorage(){
    // One thing at a time: while a save or a report item is on its way, the actions that would cross it wait.
    const current=localModel(),models=available(),saving=!!pendingEmbed,busy=saving||reporting;
    // A text field commits on blur. Don't let a key typed during a switch
    // land on the destination diagram when the host acknowledges the update.
    for(const area of document.querySelectorAll('header,main'))area.inert=!!pendingEmbed?.switching;
    const canSave=!!context?.bookId&&context.canEmbed&&!context.embedError;
    $('embed').disabled=!canSave||busy||refreshing;
    $('embed').title=!canSave?context?.embedError||'Click the tab of an Excel workbook and return here to save the diagram with it.':
        'Save this diagram and all workbook changes in '+context.workbook+' (Ctrl+S)';
    $('modelList').hidden=!models.length;
    const titles=models.map(m=>m.diagram.title.trim()||'Untitled diagram');
    const options=models.map((m,i)=>[m.id,titles[i]+(titles.lastIndexOf(titles[i])!==titles.indexOf(titles[i])?' ('+(i+1)+')':'')]);
    fill('modelPick',options,current?.id||'','New diagram');
    $('modelPick').disabled=busy||refreshing;
    $('modelPick').title=current?.diagram.title||'Choose a diagram stored in this workbook';
    $('embedError').textContent=context?.embedError||'';
    $('embedError').hidden=!context?.embedError;
    for(const id of ['blank','example','try','open','save'])$(id).disabled=busy;
    $('report').disabled=!doc.nodes.length||busy;
    $('refresh').disabled=busy||refreshing;
    const mode=origin?origin.workbook:'Causal diagram';
    const note=saving?(pendingEmbed.switching?'Updating diagram…':'Saving workbook…'):changed()?'Unsaved changes':origin?'Workbook diagram':'Not in a workbook';
    $('subtitle').textContent=note+' · '+mode;
    $('subtitle').title=$('subtitle').textContent;
}
function confirmAnchors(entry,d){
    const ids=new Set(entry.verified);
    verified.clear();
    for(const n of d.nodes)if(n.link&&ids.has(n.id))verified.add(binding(n));
}
function showStored(entry){
    const d=parseModel(JSON.stringify(entry.diagram));
    load(d,entry);
    const missing=d.nodes.filter(needsReview).length;
    status('Opened '+d.title+' from '+context.workbook+'.'+(missing?' Review the unresolved column links.':''),missing?'warning':'');
}
// Reapply only links untouched since the previous snapshot. Both user edits
// and undo/redo history must survive a worksheet rename or column insertion.
function syncAnchors(entry,oldText,resume=null){
    const next=parseModel(JSON.stringify(entry.diagram));
    const oldLinks=new Map(JSON.parse(oldText).nodes.map(n=>[n.id,n.link]));
    const newLinks=new Map(next.nodes.map(n=>[n.id,n.link]));
    function update(text){
        const d=JSON.parse(text),used=new Set();
        for(const n of d.nodes){
            if(!n.link)continue;
            const previous=oldLinks.get(n.id),link=newLinks.get(n.id);
            if(link&&previous&&key(previous)===key(n.link))n.link=link;
            const address=locationKey(n.link);
            if(used.has(address))return text;
            used.add(address);
        }
        return JSON.stringify(d);
    }
    const now=JSON.stringify(doc);
    checkpoint=JSON.stringify(next);
    const rebased=now===oldText?checkpoint:update(now);
    if(now!==rebased)doc=JSON.parse(rebased);
    undo=undo.map(update);redo=redo.map(update);
    confirmAnchors(entry,next);
    // Only restore the exact draft that was confirmed in the unchanged source
    // workbook. Never transfer confirmations to a different book or later edit.
    if(resume?.id===entry.id&&resume.token===draftToken&&now===rebased){
        const confirmed=new Set(resume.verified);
        for(const n of doc.nodes)if(n.link&&confirmed.has(n.id))verified.add(binding(n));
    }
    dirty();
}
function openChoice(id){
    if(!id){load(empty());return}
    if(!stored(id))return status('The workbook changed. Choose the diagram again.','warning');
    try{
        showStored(stored(id));
        post('activate',{id,bookId:context.bookId});
    }catch(e){status(e.message,'error')}
}
$('modelPick').onchange=()=>{
    const picker=$('modelPick'),targetId=picker.value,current=localModel()?.id||'';
    // Keep the picker on the displayed diagram until a switch actually succeeds.
    picker.value=current;
    if(targetId===current||pendingEmbed||refreshing||!context)return;
    const {bookId,revision}=context,source=documentNumber;
    const proceed=update=>{
        if(context?.bookId!==bookId||context.revision!==revision||source!==documentNumber||
            (targetId&&!stored(targetId)))return status('The workbook changed. Choose the diagram again.','warning');
        if(update&&changed())embed(targetId);
        else openChoice(targetId);
    };
    if(!changed())return proceed(false);
    const canUpdate=!$('embed').disabled&&(!origin||current);
    const detail=canUpdate?'Update keeps the edits in the open workbook. Save the workbook to keep them on disk.':
        'Cancel to keep editing, or discard the changes to switch diagrams.';
    ask('Unsaved changes to “'+(doc.title.trim()||'Untitled diagram')+'”',detail,'Discard',
        ()=>proceed(false),canUpdate?()=>proceed(true):null);
};
function nextId(){let i=1;while(node('v'+i))i++;return 'v'+i}
function freeSpot(){
    for(let i=0;i<300;i++){
        const x=(i%3-1)*222,y=(Math.floor(i/3)-1)*124;
        if(doc.nodes.every(n=>Math.abs(x-n.x)>width+20||Math.abs(y-n.y)>height+28))return {x,y};
    }
    return {x:0,y:0};
}
const fallback=l=>l.heading.trim()||'Column '+l.column;
function insert(label,hidden,link=null,position=null){
    const {x,y}=position||freeSpot();
    const n={...makeNode(nextId(),label,limit(x),limit(y)),hidden,link};
    if(link)verified.add(binding(n));
    doc.nodes.push(n);return n.id;
}
function add(label,hidden,link=null,position=null){
    if(doc.nodes.length>=MAX)return status('A diagram can hold up to '+MAX+' variables.','warning');
    mutate(()=>{selected=insert(label,hidden,link,position);editing=false},!position);
    if(!doc.exposure||!doc.outcome)status('Choose exposure and outcome in Total effect. Click a variable to edit it.');
}
function setRole(n,r){
    if(n.id===doc.exposure)doc.exposure='';
    if(n.id===doc.outcome)doc.outcome='';
    n.hidden=r==='u';
    if(n.hidden)n.link=null;
    if(r==='x')doc.exposure=n.id;
    if(r==='y')doc.outcome=n.id;
}
function findLink(l,except=''){return doc.nodes.find(n=>n.id!==except&&n.link&&locationKey(n.link)===locationKey(l))}
function bind(id,link){
    const n=node(id);if(!n||!link)return;
    const used=findLink(link,n.id);
    if(used)return status('This column is already linked to '+name(used.id)+'. Unlink it there first.','warning');
    const original=n.link?n.link.workbook+' · '+address(n.link)+' · '+fallback(n.link)+' → ':'';
    const read=tray;
    ask('Link '+name(n.id)+'?',original+link.workbook+' · '+address(link)+' · '+fallback(link)+'. The diagram label stays unchanged. The variable will be marked as measured.','Link column',()=>{
        if(read!==tray||!tray.includes(link)||node(id)!==n)return status('Read headings again before linking.','warning');
        mutate(()=>{n.link=link;n.hidden=false;verified.add(binding(n))});
        status('Linked to '+address(link)+'.');
    });
}
function addHeading(link,position){
    const old=findLink(link);
    if(old){selectNode(old.id);return}
    add(bounded(fallback(link),160),false,link,position);
}
function resetTray(){
    tray=[];reading=false;$('read').disabled=refreshing;
    $('scope').textContent='Row 0 uses letters only.';renderTray();renderInspector();renderLinks();
}
function renderTray(){
    const t=$('tray');t.replaceChildren();
    // These captions come from the saved diagram, without a new worksheet read.
    const list=$('savedLinks');list.replaceChildren();
    const saved=localModel()&&!tray.length?doc.nodes.filter(n=>n.link):[];
    list.hidden=!saved.length;
    $('headingListTitle').textContent=saved.length?'Saved column links':'Column headings';
    $('emptyTray').hidden=!!tray.length;
    $('emptyTray').textContent=saved.length?'Select a link to inspect its variable. Read headings to add or relink columns.':
        context?.bookId?'Choose Read headings to see the selected columns.':'Click the tab of a workbook in StatsDirect and return here. You can also draw without a workbook.';
    for(const n of saved){
        const link=n.link,review=needsReview(n);
        const b=button(list,'',()=>{clearTool();selectNode(n.id)});
        b.title=(review?'Review link':'View variable')+' · '+name(n.id)+' · '+address(link)+' · '+fallback(link);
        el(b,'span',link.column,'badge');el(b,'span',fallback(link),'name');el(b,'span',review?'!':'✓','marker');
        b.classList.toggle('unresolved',!!review);
    }
    let more=0;
    tray.forEach((link,i)=>{
        const n=findLink(link);
        if(!n)more++;
        const b=button(t,'',()=>addHeading(link));
        b.draggable=true;b.dataset.index=i;
        b.ondragstart=e=>{e.dataTransfer.setData('application/x-statsdirect-heading',String(i));e.dataTransfer.effectAllowed='copy'};
        b.ondragend=()=>$('stage').classList.remove('dragOver');
        b.title=(n?'Edit link for '+name(n.id):'Add variable')+' · '+address(link)+' · '+fallback(link);
        el(b,'span',link.column,'badge');el(b,'span',fallback(link),'name');el(b,'span',n?(needsReview(n)?'!':'✓'):'+','marker');
    });
    $('addall').hidden=more===0;
    $('addall').textContent='Add remaining ('+more+')';
}
function readHeaders(){
    if(!context?.bookId||reading||refreshing)return;
    const row=$('row').valueAsNumber,first=$('first').value.trim().toUpperCase(),last=$('last').value.trim().toUpperCase();
    if(!Number.isInteger(row)||row<0||row>1048576||![first,last].every(c=>/^[A-Z]{1,3}$/.test(c)))return status('Enter a heading row and column letters. Use row 0 for letters only.','error');
    const {revision,bookId}=context;
    reading=true;$('read').disabled=true;
    post('headers',{bookId,revision,sheet:$('sheet').value,row,first,last});
}
function onContext(msg){
    const switched=lastBook!==msg.bookId, recheck=switched||context?.revision!==msg.revision;
    if(refreshing)status(msg.bookId?'Worksheet selection refreshed. Read headings to view the chosen columns.':'Click the tab of a workbook and return here.');
    refreshing=false;$('refresh').disabled=false;
    if(recheck)verified.clear();
    context=msg;lastBook=msg.bookId;
    $('book').textContent=msg.workbook||'No workbook selected';$('book').title=msg.workbook||'';
    $('reader').hidden=!msg.bookId||!msg.sheets?.length;
    fill('sheet',(msg.sheets||[]).map(n=>[n,n]),msg.sheet);
    for(const id of ['first','last','row'])$(id).value=msg[id]??'';
    resetTray();renderStorage();
    const active=stored(msg.library?.active),current=localModel();
    if(!pendingEmbed&&recheck&&current){
        origin.workbook=msg.workbook;
        syncAnchors(current,checkpoint,msg.resume);
        const missing=doc.nodes.some(needsReview);
        status(missing?'Review unresolved column links.':'Workbook links checked.',missing?'warning':'');
    }else if(!pendingEmbed&&switched&&active&&!working()&&(origin||checkpoint===JSON.stringify(empty()))){
        showStored(active);return;
    }else if(switched&&origin&&origin.bookId!==msg.bookId){
        status('Kept the diagram from '+origin.workbook+'. Click that workbook’s tab and return here to update it.','warning');
    }
    render();
}
function onHeaders(msg){
    if(!reading||refreshing)return;
    if(context?.bookId!==msg.bookId||context?.revision!==msg.revision||$('sheet').value!==msg.sheet||Number($('row').value)!==msg.row||$('first').value.trim().toUpperCase()!==msg.first||$('last').value.trim().toUpperCase()!==msg.last){
        return;
    }
    reading=false;$('read').disabled=false;
    tray=msg.headers.map(h=>({workbook:msg.workbook,sheet:msg.sheet,row:msg.row,column:h.column,heading:String(h.heading)}));
    $('scope').textContent=tray.length+' columns'+(msg.skipped?' · '+msg.skipped+' skipped':'')+' · '+(msg.row?'Only row '+msg.row:'Letters only');
    render();
    status(tray.length?'Click a heading to add it. Drag it onto an existing variable to link it.':'No usable columns in this range. Check hidden, merged or formula headings.',tray.length?'':'warning');
}
$('read').onclick=readHeaders;
$('refresh').onclick=()=>{
    refreshing=true;$('refresh').disabled=true;
    resetTray();renderStorage();status('Refreshing the workbook selection…');post('refresh');
};
for(const id of ['sheet','row','first','last'])$(id).oninput=resetTray;
$('addall').onclick=()=>{
    const more=tray.filter(l=>!findLink(l));
    if(doc.nodes.length+more.length>MAX)return status('Choose fewer columns. A diagram can hold up to '+MAX+' variables.','warning');
    mutate(()=>{for(const l of more)insert(bounded(fallback(l),160),false,l);editing=false;selected=''},true);
};
$('addform').onsubmit=e=>{
    e.preventDefault();const s=$('name').value.trim();
    if(!s)return status('Enter a variable name.','warning');
    add(s,$('unmeasured').checked);$('name').value='';$('unmeasured').checked=false;
};
function selectNode(id){
    if(!node(id))return;
    if(connecting){
        if(!start){start=id;selected=id;$('from').value=id;hint();draw();return}
        const source=start;connecting=false;start='';$('from').value=source;$('to').value=id;
        propose(source,id,false);return;
    }
    selected=id;editing=true;cycle=null;status();render();
}
function propose(a,b,remove){
    if(!node(a)||!node(b))return;
    cycle=null;highlighted=[];connecting=false;start='';
    if(edge(a,b)){
        if(!remove){render();return status('This arrow already exists. Select it to remove it.','warning')}
        mutate(()=>{doc.edges=doc.edges.filter(e=>e[0]!==a||e[1]!==b)});
        return status('Removed '+name(a)+' → '+name(b)+'. Undo restores it.');
    }
    cycle=G.loop(doc.edges,a,b);
    if(cycle){
        render();
        return status(a===b?'A variable cannot point to itself.':'Arrow blocked. This would close the loop '+cycle.map(name).join(' → ')+'.','error');
    }
    if(doc.edges.length>=maxArrows)return status('A diagram can hold up to '+maxArrows+' arrows.','warning');
    mutate(()=>{doc.edges.push([a,b]);editing=false});
    status('Added '+name(a)+' → '+name(b)+'.');
}
function changePair(){
    cycle=null;status();connecting=false;start='';hint();draw();
}
function hint(){
    const remove=edge($('from').value,$('to').value);
    $('edge').textContent=remove?'Remove arrow':'Add arrow';
    $('edge').disabled=!doc.nodes.length;
    $('connect').disabled=doc.nodes.length<2;
    $('connect').setAttribute('aria-pressed',String(connecting));
    $('map').classList.toggle('connecting',connecting);
    $('hint').textContent=connecting?(start?'Select the effect of '+name(start)+'. Esc cancels.':'Select the cause, then its effect. Esc cancels.'):'Drag a variable to move it. Click an arrow to select it for removal.';
}
$('from').onchange=$('to').onchange=changePair;
$('connect').onclick=()=>{connecting=!connecting;cycle=null;start='';status();hint();draw()};
$('edge').onclick=()=>propose($('from').value,$('to').value,true);
$('undo').onclick=()=>history(undo,redo);
$('redo').onclick=()=>history(redo,undo);
$('showEffect').onclick=()=>{editing=false;selected='';clearTool();status();render()};
$('showNode').onclick=()=>{editing=true;selected=selected||doc.nodes[0]?.id||'';clearTool();status();render()};
$('nodePick').onchange=()=>selectNode($('nodePick').value);
$('title').onchange=()=>mutate(()=>{doc.title=$('title').value.trim()||'Untitled diagram'});
$('title').onkeydown=e=>{if(e.key==='Enter')$('title').blur()};
for(const field of ['label','group','time','pin','role']){
    $(field).onchange=()=>{
        const n=node(selected);if(!n)return;
        const input=$(field),v=input.value.trim();
        if(field==='label'&&!v){input.value=n.label;return status('A variable needs a display name.','warning')}
        if(field==='time'&&!input.validity.valid){renderInspector();return status('Time order must be a whole number from 0 to 999.','error')}
        const apply=()=>mutate(()=>{
            if(field==='role')setRole(n,v);
            else n[field]=field==='pin'?input.checked:field==='time'?(v===''?null:Number(v)):v;
        });
        if(field==='role'&&v==='u'&&n.link){
            input.value=role(n);
            ask('Mark as unmeasured?','This removes the column link and excludes the variable from adjustment. The arrows stay in place.','Mark unmeasured',apply);
        }else apply();
    };
}
$('column').onchange=()=>{$('link').disabled=$('column').value===''};
$('link').onclick=()=>{if($('column').value!=='')bind(selected,tray[Number($('column').value)])};
$('unlink').onclick=()=>mutate(()=>{node(selected).link=null});
$('delete').onclick=()=>{
    const n=node(selected);if(!n)return;
    ask('Remove '+name(n.id)+'?','The incident arrows will also be removed. You can undo this change.','Remove',()=>{
        mutate(()=>{doc.nodes=doc.nodes.filter(m=>m!==n);doc.edges=doc.edges.filter(e=>!e.includes(n.id));editing=false});
    });
};
for(const k of ['x','y'])$(k).onchange=()=>mutate(()=>{doc[k==='x'?'exposure':'outcome']=$(k).value});
$('clear').onclick=()=>mutate(()=>{doc.adjust=[]});
$('groups').onclick=()=>mutate(()=>{doc.groups=!doc.groups},true);
function renderInspector(){
    const n=node(selected);
    $('showNode').disabled=!doc.nodes.length;
    if(!n)editing=false;
    $('showNode').setAttribute('aria-pressed',String(editing));
    $('showEffect').setAttribute('aria-pressed',String(!editing));
    $('analysis').hidden=editing;$('inspector').hidden=!editing;
    if(!editing)return;
    fill('nodePick',doc.nodes.map(m=>[m.id,name(m.id)]),selected);
    for(const field of ['label','time','group'])if($(field)!==document.activeElement)$(field).value=n[field]??'';
    $('pin').checked=n.pin;$('role').value=role(n);
    $('groupList').replaceChildren(...Array.from(new Set(doc.nodes.map(m=>m.group).filter(Boolean)),v=>new Option(v,v)));
    const l=n.link;
    $('bound').textContent=l?l.workbook+' · '+address(l)+'\n'+fallback(l)+(needsReview(n)?'\nReview this link. Read its headings again and confirm.':''):n.hidden?'Unmeasured. Linking a column marks this variable as measured.':'No column linked. The diagram still treats this variable as measured.';
    let index=l?tray.findIndex(m=>key(m)===key(l)):-1;
    if(index<0&&l?.heading.trim()){
        const candidates=tray.filter(m=>m.heading.normalize('NFC')===l.heading.normalize('NFC'));
        if(candidates.length===1&&!findLink(candidates[0],n.id))index=tray.indexOf(candidates[0]);
    }
    fill('column',tray.map((m,i)=>[String(i),m.column+' · '+fallback(m)]),index<0?'':String(index),tray.length?'Choose a column':'Read headings first');
    $('link').disabled=index<0;$('unlink').disabled=!l;
}
function renderLinks(){
    const stale=doc.nodes.filter(needsReview),area=$('review');
    $('reviewArea').hidden=!stale.length;
    area.replaceChildren();
    if(!stale.length)return;
    el(area,'div','Review '+stale.map(n=>name(n.id)).join(', ')+'. Read the original headings or relink each variable. Graph checks still use your stated assumptions.');
    const same=stale.filter(n=>tray.some(l=>key(l)===key(n.link)));
    if(same.length)button(area,'Review '+same.length+' matching links',()=>{
        const read=tray;
        ask('Confirm matching columns?',tray[0].workbook+' · '+same.map(n=>name(n.id)+' → '+address(n.link)).join(', ')+'. Confirm the same variables are still in those positions. Only the filename, headings and locations were compared.','Confirm',()=>{
            if(read!==tray||!same.every(n=>node(n.id)===n&&tray.some(l=>key(l)===key(n.link))))return status('Re-read the headings.','warning');
            same.forEach(n=>verified.add(binding(n)));render();status('Matching links confirmed for this session.');
        });
    },'full');
}
// What the Total effect tab states, as data. The report item is written from the same findings, so the two cannot disagree.
function analysed(){
    const conflict=doc.edges.find(([a,b])=>node(a).time!=null&&node(b).time!=null&&node(a).time>node(b).time);
    if(conflict)return {state:'time',conflict};
    if(!doc.exposure||!doc.outcome||doc.exposure===doc.outcome)return {state:'choose'};
    try{return {state:'checked',result:G.analyse(ids(),doc.edges,doc.exposure,doc.outcome,doc.nodes.filter(n=>n.hidden).map(n=>n.id),doc.adjust)}}
    catch(e){return {state:'failed',message:e.message}}
}
const timeText=c=>name(c[0])+' occurs later than '+name(c[1])+'. Revise the arrow or the time order in Variable.';
const noSet=r=>r.complete?'No sufficient set among measured variables.':'Search incomplete.';
const qualifier=r=>(!r.complete?'Search limited. Other sets may exist. ':'')+(r.minimal.length>12?'Showing 12 of '+r.minimal.length+' sets. ':'')+'Under the arrows and measurement assumptions shown.'+(!r.directed?' No directed path connects exposure to outcome.':'');
function verdict(r,z){
    const {open,directed,bad,colliders,ok}=r;
    if(ok){
        let why='All non-causal paths are blocked for this total effect.';
        if(z.length===1&&edge(z[0],doc.exposure)&&edge(z[0],doc.outcome))
            why='Blocks '+pathText([doc.exposure,z[0],doc.outcome])+'.';
        return {title:z.length?'Sufficient under this DAG':'No adjustment needed',why,path:[]};
    }
    if(bad&&directed?.includes(bad))return {title:'Blocks a causal path',why:'Adjusting for '+name(bad)+' blocks '+pathText(directed)+'.',path:directed};
    if(open&&colliders.length)return {title:'Open collider path',why:'Conditioning on a collider or its descendant can open this path. '+pathText(open)+'.',path:open};
    if(open)return {title:'Open non-causal path',why:pathText(open)+'.',path:open};
    if(bad)return {title:'Invalid for the total effect',why:name(bad)+' is downstream of a variable on a causal path.',path:[]};
    return {title:'Insufficient adjustment',why:'Check the proposed adjustment set.',path:[]};
}
function renderAnalysis(){
    const measured=doc.nodes.filter(n=>!n.hidden).map(n=>[n.id,name(n.id)]);
    fill('x',measured,doc.exposure,'Choose exposure');fill('y',measured,doc.outcome,'Choose outcome');
    const sets=$('sets'),choices=$('choices'),assessment=$('assessment');
    sets.replaceChildren();choices.replaceChildren();assessment.replaceChildren();
    $('qualifier').textContent='';$('choose').hidden=true;
    highlighted=[];
    const found=analysed();
    if(found.state==='time'){
        highlighted=found.conflict;sets.textContent='Check time order';
        $('qualifier').textContent=timeText(found.conflict);return;
    }
    if(found.state==='choose'){
        sets.textContent='Choose two different measured variables.';
        $('qualifier').textContent='Select a variable to change its measurement status.';return;
    }
    if(found.state==='failed'){sets.textContent='Cannot check adjustment.';$('qualifier').textContent=found.message;return}
    const z=doc.adjust,result=found.result;
    const {minimal,ok}=result;
    if(!minimal.length)sets.textContent=noSet(result);
    for(const s of minimal.slice(0,12)){
        const b=button(sets,'',()=>mutate(()=>{doc.adjust=[...s]}));
        el(b,'span',s.length?labels(s):'No adjustment needed');
        const picked=s.length===z.length&&s.every(v=>z.includes(v));
        el(b,'span',picked?'✓ In use':'Use','use');
        b.setAttribute('aria-pressed',String(picked));
    }
    $('qualifier').textContent=qualifier(result);
    $('choose').hidden=false;$('clear').disabled=!z.length;
    for(const n of doc.nodes.filter(n=>!['x','y'].includes(role(n)))){
        const l=el(choices,'label',null,'check'),box=el(l,'input');
        box.type='checkbox';box.value=n.id;box.checked=z.includes(n.id);box.disabled=n.hidden;
        el(l,'span',name(n.id)+(n.hidden?' · unmeasured':''));
        box.onchange=()=>mutate(()=>{doc.adjust=box.checked?[...z,n.id]:z.filter(id=>id!==n.id)});
    }
    if(!choices.children.length)el(choices,'span','No other variables.','sub');
    assessment.dataset.tone=ok?'':'error';
    function explain(title,why){
        el(assessment,'strong',title);el(assessment,'div',why);
    }
    const v=verdict(result,z);
    highlighted=v.path;explain(v.title,v.why);
}
function render(){
    if($('title')!==document.activeElement)$('title').value=doc.title;
    $('undo').disabled=!undo.length;$('redo').disabled=!redo.length;
    $('tidy').disabled=!doc.nodes.length;$('export').disabled=!doc.nodes.length;
    $('groups').setAttribute('aria-pressed',String(doc.groups));
    const opts=doc.nodes.map(n=>[n.id,name(n.id)]);
    const second=opts.length===2&&$('to').options.length===1;
    fill('from',opts,$('from').value||doc.outcome);
    fill('to',opts,second?opts[1][0]:$('to').value||doc.exposure||doc.nodes[1]?.id);
    $('welcome').hidden=!!doc.nodes.length;
    renderTray();renderInspector();renderLinks();renderAnalysis();hint();draw();
    const linked=doc.nodes.filter(n=>n.link&&!needsReview(n)).length, stale=doc.nodes.filter(needsReview).length;
    $('stats').textContent=doc.nodes.length+' variables  ·  '+doc.edges.length+' arrows  ·  '+linked+' linked'+(stale?'  ·  '+stale+' links to review':'');
}
// Positions are model coordinates. Resizing, zoom and panning only change the view.
function bounds(ns,pad=24){
    const xs=ns.map(n=>n.x),ys=ns.map(n=>n.y);
    const left=Math.min(...xs)-width/2-pad,top=Math.min(...ys)-height/2-pad;
    return {left,top,w:Math.max(...xs)+width/2+pad-left,h:Math.max(...ys)+height/2+pad-top};
}
function resetView(){autoFit=true;pan={x:0,y:0};scale=1}
function point(e){
    const p=new DOMPoint(e.clientX,e.clientY).matrixTransform($('map').getScreenCTM().inverse());
    return {x:Math.round(p.x),y:Math.round(p.y)};
}
function zoom(factor){
    if(!doc.nodes.length)return;
    autoFit=false;scale=Math.max(.08,Math.min(3,scale*factor));draw();
}
$('fit').onclick=()=>{resetView();draw()};
$('out').onclick=()=>zoom(.82);$('in').onclick=()=>zoom(1.22);
const map=$('map');
map.onwheel=e=>{e.preventDefault();zoom(e.deltaY<0?1.1:1/1.1)};
new ResizeObserver(()=>draw()).observe(map);
function arrange(){
    const degree=new Map(ids().map(id=>[id,0])),level=new Map(ids().map(id=>[id,0]));
    for(const [,v] of doc.edges)degree.set(v,degree.get(v)+1);
    const queue=ids().filter(v=>!degree.get(v));
    for(const id of queue)for(const [u,v] of doc.edges)if(u===id){
        level.set(v,Math.max(level.get(v),level.get(u)+1));
        degree.set(v,degree.get(v)-1);if(!degree.get(v))queue.push(v);
    }
    const rows=[];
    for(const n of doc.nodes)(rows[level.get(n.id)]??=[]).push(n);
    const placed=doc.nodes.filter(n=>n.pin);
    for(let j=0;j<rows.length;j++){
        const row=rows[j].sort((a,b)=>a.group.localeCompare(b.group)||a.x-b.x);
        row.forEach((n,i)=>{
            if(n.pin)return;
            n.x=Math.round((i-(row.length-1)/2)*230);n.y=j*142;
            while(placed.some(m=>Math.abs(m.x-n.x)<width+24&&Math.abs(m.y-n.y)<height+34))n.x+=230;
            placed.push(n);
        });
    }
}
$('tidy').onclick=()=>mutate(arrange,true);
function clip(s,limit){
    const t=Array.from(s);return t.length<=limit?s:t.slice(0,limit-1).join('')+'…';
}
const metrics=document.createElement('canvas').getContext('2d');
function textFit(text,px,font){
    metrics.font=font+' "Segoe UI", sans-serif';
    if(metrics.measureText(text).width<=px)return text;
    let s=Array.from(text);while(s.length&&metrics.measureText(s.join('')+'…').width>px)s.pop();
    return s.join('')+'…';
}
function labelAt(parent,x,y,text,opts={}){
    return svg(parent,'text',{x,y,'text-anchor':'middle','font-size':14,'font-family':'Segoe UI, sans-serif',fill:'#153754',...opts},text);
}
function edgePath(a,b,alt){
    const dx=b.x-a.x,dy=b.y-a.y,length=Math.hypot(dx,dy)||1;
    const nx=-dy/length,ny=dx/length;
    function anchor(n,dir,k,offset){
        const vx=dir*dx*.5+nx*k,vy=dir*dy*.5+ny*k;
        const f=1/Math.max(Math.abs(vx)/(width/2+offset),Math.abs(vy)/(height/2+offset),.001);
        return {x:n.x+vx*f,y:n.y+vy*f};
    }
    function geometry(k){
        return [anchor(a,1,k,1),{x:(a.x+b.x)/2+nx*k,y:(a.y+b.y)/2+ny*k},anchor(b,-1,k,3)];
    }
    const nearby=doc.nodes.filter(n=>n!==a&&n!==b&&n.x>=Math.min(a.x,b.x)-200&&n.x<=Math.max(a.x,b.x)+200&&n.y>=Math.min(a.y,b.y)-175&&n.y<=Math.max(a.y,b.y)+175);
    let best=null,penalty=Infinity;
    for(const k of (alt?[75,-75,165,-165,250,-250]:[0,-90,90,-172,172,-260,260])){
        const [p,c,q]=geometry(k);
        let score=0;
        for(const n of nearby){
            for(let i=0;i<=18;i++){
                const t=i/18,s=1-t;
                if(Math.abs(n.x-(s*s*p.x+2*s*t*c.x+t*t*q.x))<width/2+7&&Math.abs(n.y-(s*s*p.y+2*s*t*c.y+t*t*q.y))<height/2+9)score++;
            }
        }
        if(score<penalty){best=[p,c,q];penalty=score}
        if(!score)break;
    }
    const [p,c,q]=best;
    return 'M '+p.x+' '+p.y+' Q '+c.x+' '+c.y+' '+q.x+' '+q.y;
}
function draw(exported=false){
    const root=exported?document.createElementNS(NS,'svg'):map;
    root.replaceChildren();
    if(!doc.nodes.length)return root;
    const w=map.clientWidth||650,h=map.clientHeight||450;
    const box=bounds(doc.nodes,doc.groups?50:30);
    if(exported){
        const b=bounds(doc.nodes,138);
        root.setAttribute('viewBox',[b.left,b.top,b.w,b.h].join(' '));root.setAttribute('width',b.w);root.setAttribute('height',b.h);
        svg(root,'title',{},doc.title);
        svg(root,'rect',{x:b.left,y:b.top,width:b.w,height:b.h,fill:'white'});
    }else{
        if(autoFit){
            scale=Math.min(w/box.w,h/box.h,1.4);
            pan={x:box.left+box.w/2,y:box.top+box.h/2};
        }
        root.setAttribute('viewBox',[pan.x-w/scale/2,pan.y-h/scale/2,w/scale,h/scale].join(' '));
    }
    const defs=svg(root,'defs');
    const colours={regular:'#58728a',path:'#147c73',danger:'#bd3d2b',chosen:'#135ca6'};
    for(const [k,c] of Object.entries(colours)){
        const m=svg(defs,'marker',{id:'tip-'+k,markerWidth:10,markerHeight:10,markerUnits:'userSpaceOnUse',refX:9,refY:5,orient:'auto'});
        svg(m,'path',{d:'M0 0 L10 5 L0 10 L2 5 Z',fill:c});
    }
    if(doc.groups){
        let i=0;
        for(const group of new Set(doc.nodes.map(n=>n.group).filter(Boolean))){
            const members=doc.nodes.filter(n=>n.group===group);
            const b=bounds(members,15),color=['#ecf2fc','#e4f5f1','#f4effb','#f9f1dd'][i++%4];
            const covered=doc.nodes.some(n=>n.group!==group&&n.x>b.left&&n.x<b.left+b.w&&n.y>b.top-15&&n.y<b.top+b.h);
            if(!covered){
                svg(root,'rect',{x:b.left,y:b.top-14,width:b.w,height:b.h+14,rx:14,fill:color,'fill-opacity':.82,stroke:'#d8e3ea'});
                const centre=members.length===1&&!doc.edges.some(([a,z])=>z===members[0].id&&Math.abs(node(a).x-members[0].x)<60);
                labelAt(root,centre?b.left+b.w/2:b.left+12,b.top+2,textFit(group,b.w-20,'600 12px'),{'text-anchor':centre?'middle':'start','font-weight':600,'font-size':12,fill:'#4d6276'});
            }else for(const n of members){
                labelAt(root,n.x,n.y-height/2-8,textFit(group,width,'600 12px'),{'font-weight':600,'font-size':12,fill:'#4d6276'});
            }
        }
    }
    const active=cycle||highlighted;
    function reachable(id,reverse){
        const result=new Set([id]);
        for(const n of result)for(const [u,v] of doc.edges)
            if(n===(reverse?v:u))result.add(reverse?u:v);
        return result;
    }
    const after=reachable(doc.exposure,false),before=reachable(doc.outcome,true);
    function drawEdge(a,b,ghost=false){
        const p=svg(root,'g',{}),d=edgePath(node(a),node(b),ghost&&edge(b,a));
        const issue=!exported&&(ghost||active.some((v,i)=>i>0&&((v===b&&active[i-1]===a)||(v===a&&active[i-1]===b))));
        const picked=!exported&&!cycle&&$('from').value===a&&$('to').value===b;
        const k=issue?'danger':picked?'chosen':after.has(a)&&before.has(b)?'path':'regular';
        if(!exported&&!ghost){
            p.dataset.edge=a+' '+b;
            svg(p,'title',{},name(a)+' → '+name(b));
            svg(p,'path',{d,stroke:'transparent','stroke-width':13,fill:'none'});
        }
        svg(p,'path',{d,fill:'none',stroke:colours[k],'stroke-width':issue||picked?2.8:2,'marker-end':'url(#tip-'+k+')','stroke-dasharray':ghost?'6 5':'none',class:'shaft'});
    }
    for(const [a,b] of doc.edges)drawEdge(a,b);
    if(!exported&&cycle?.length>2)drawEdge(cycle[0],cycle[1],true);
    for(const n of doc.nodes){
        const r=role(n),z=doc.adjust.includes(n.id),chosen=!exported&&(n.id===selected||n.id===start);
        const c=r==='x'?['#e0f4ef','#096a62']:r==='y'?['#dfedff','#175998']:z?['#f1effc','#65469b']:['#ffffff','#476580'];
        const group=svg(root,'g',{transform:'translate('+n.x+' '+n.y+')'});
        if(!exported){group.dataset.node=n.id;group.setAttribute('role','button');group.setAttribute('aria-label',name(n.id))}
        const source=n.link?n.link.column+(needsReview(n)?' ?':'')+' · ':'';
        const caption=({x:'Exposure',y:'Outcome',u:'Unmeasured',other:z?'Adjusted':'Measured'})[r];
        svg(group,'title',{},exported?n.label:name(n.id)+(n.link?' · '+address(n.link)+' · '+fallback(n.link):'')+(n.time!=null?' · Time '+n.time:''));
        if(chosen)svg(group,'rect',{x:-width/2-4,y:-height/2-4,width:width+8,height:height+8,rx:13,stroke:'#398ce0',fill:'none','stroke-width':2});
        svg(group,'rect',{class:'outline',x:-width/2,y:-height/2,width,height,rx:10,stroke:!exported&&cycle?.includes(n.id)?colours.danger:c[1],'stroke-width':1.6,'stroke-dasharray':n.hidden?'6 4':'none',fill:c[0]});
        labelAt(group,0,-3,textFit(n.label,width-16,'600 15px'),{'font-weight':600,'font-size':15,fill:r==='other'&&!z?'#183550':c[1]});
        labelAt(group,0,18,(exported?'':source)+caption+(!exported&&n.pin?' · Pinned':''),{'font-size':12,fill:!exported&&needsReview(n)?'#975409':c[1]});
        if(!exported){
            for(const side of [-1,1]){
                const port=svg(group,'circle',{class:'port',cx:side*width/2,cy:0,r:7,fill:'white',stroke:'#135ca6','stroke-width':2});
                svg(port,'title',{},'Drag to a variable to draw an arrow');
            }
        }
    }
    return root;
}
// A pointer stays captured by the SVG while its child nodes are redrawn.
map.onpointerdown=e=>{
    if(e.button!==0)return;
    const id=e.target.closest('[data-node]')?.dataset.node;
    const pair=e.target.closest('[data-edge]')?.dataset.edge;
    const n=node(id);
    e.preventDefault();
    drag={id,pair,port:!!e.target.closest('.port'),cx:e.clientX,cy:e.clientY,x:n?.x??pan.x,y:n?.y??pan.y,before:JSON.stringify(doc),moved:false};
    map.setPointerCapture(e.pointerId);
};
map.onpointermove=e=>{
    if(!drag||drag.pair||(connecting&&!drag.id))return;
    const dx=e.clientX-drag.cx,dy=e.clientY-drag.cy;
    if(!drag.moved&&Math.hypot(dx,dy)<4)return;
    drag.moved=true;
    if(drag.port||connecting){
        drag.port=true;
        const a=node(drag.id),b=point(e);
        const target=document.elementFromPoint(e.clientX,e.clientY)?.closest('[data-node]')?.dataset.node;
        drag.target=target;
        const blocked=target&&G.loop(doc.edges,a.id,target),ink=blocked?'danger':'chosen';
        map.querySelector('#previewArrow')?.remove();
        map.querySelectorAll('.hovered').forEach(n=>n.classList.remove('hovered'));
        if(target)map.querySelector('[data-node="'+target+'"]')?.classList.add('hovered');
        svg(map,'path',{id:'previewArrow',d:edgePath(a,target?node(target):b,false),stroke:blocked?'#bd3d2b':'#135ca6','stroke-width':2,'stroke-dasharray':'6 4',fill:'none','marker-end':'url(#tip-'+ink+')','pointer-events':'none'});
        return;
    }
    autoFit=false;
    if(drag.id){
        const n=node(drag.id);if(!n)return;
        n.x=limit(drag.x+dx/scale);n.y=limit(drag.y+dy/scale);
    }else pan={x:drag.x-dx/scale,y:drag.y-dy/scale};
    draw();
};
map.onpointercancel=()=>{
    if(drag?.moved&&drag.id)doc=JSON.parse(drag.before);
    drag=null;draw();
};
map.onpointerup=e=>{
    const d=drag;drag=null;
    if(!d)return;
    if(d.moved&&d.port){
        if(d.target){$('from').value=d.id;$('to').value=d.target;propose(d.id,d.target,false)}
        else draw();
        return;
    }
    if(d.moved){if(d.id)mutate(()=>{},false,d.before);return}
    if(d.id){selectNode(d.id);return}
    if(d.pair){
        const [a,b]=d.pair.split(' ');$('from').value=a;$('to').value=b;
        changePair();status('Selected '+name(a)+' → '+name(b)+'. Choose Remove arrow below to remove it.');return;
    }
    selected='';editing=false;clearTool();status();render();
};
map.ondragover=e=>{
    if(!e.dataTransfer.types.includes('application/x-statsdirect-heading'))return;
    e.preventDefault();e.dataTransfer.dropEffect='copy';$('stage').classList.add('dragOver');
};
map.ondragleave=()=>$('stage').classList.remove('dragOver');
map.ondrop=e=>{
    e.preventDefault();$('stage').classList.remove('dragOver');
    const value=e.dataTransfer.getData('application/x-statsdirect-heading');
    if(!/^\d+$/.test(value)||!tray[Number(value)])return;
    const link=tray[Number(value)],target=e.target.closest('[data-node]')?.dataset.node;
    const loc=point(e);
    if(target)bind(target,link);
    else addHeading(link,loc);
};
function parseModel(text){
    const d=JSON.parse(text);
    const check=(condition,why)=>{if(!condition)throw Error(why||'Invalid or unsupported diagram. No changes made.')};
    const str=(s,n)=>typeof s==='string'&&s.length<=n&&!/[\u0000-\u0008\u000b\u000c\u000e-\u001f\uD800-\uDFFF]/u.test(s);
    check(d&&d.format==='StatsDirect-DAG'&&d.version===1&&str(d.title,100)&&typeof d.groups==='boolean');
    check(Array.isArray(d.nodes)&&d.nodes.length<=MAX&&Array.isArray(d.edges)&&d.edges.length<=maxArrows&&Array.isArray(d.adjust));
    const nodes=d.nodes.map(n=>{
        check(n&&typeof n.id==='string'&&/^[A-Za-z0-9_-]{1,50}$/.test(n.id)&&str(n.label,160)&&n.label.trim()&&str(n.group,40));
        check([n.x,n.y].every(v=>Number.isFinite(v)&&Math.abs(v)<=50000)&&typeof n.hidden==='boolean'&&typeof n.pin==='boolean');
        check(n.time===null||Number.isInteger(n.time)&&n.time>=0&&n.time<=999);
        let link=null;
        if(n.link!==null){
            const {workbook,sheet,row,column,heading}=n.link;
            check(!n.hidden&&str(workbook,512)&&workbook.trim()&&!/[\\/]/.test(workbook)&&str(sheet,100)&&sheet.trim()&&Number.isInteger(row)&&row>=0&&row<=1048576&&validColumn(column)&&str(heading,512)&&(row!==0||!heading));
            link={workbook,sheet,row,column,heading};
        }
        return {id:n.id,label:n.label,x:n.x,y:n.y,group:n.group,time:n.time,pin:n.pin,hidden:n.hidden,link};
    });
    const all=nodes.map(n=>n.id),measured=nodes.filter(n=>!n.hidden).map(n=>n.id),links=nodes.filter(n=>n.link).map(n=>locationKey(n.link));
    check(new Set(all).size===all.length&&new Set(links).size===links.length);
    check(d.edges.every(e=>Array.isArray(e)&&e.length===2&&e.every(id=>all.includes(id)))&&new Set(d.edges.map(e=>e.join(' '))).size===d.edges.length);
    check(!G.findCycle(all,d.edges),'This diagram has a directed cycle. The current diagram has been kept.');
    check([d.exposure,d.outcome].every(id=>id===''||measured.includes(id)));
    check(d.adjust.every(id=>measured.includes(id)&&id!==d.exposure&&id!==d.outcome)&&new Set(d.adjust).size===d.adjust.length);
    return {format:d.format,version:1,title:d.title,nodes,edges:d.edges,exposure:d.exposure,outcome:d.outcome,adjust:d.adjust,groups:d.groups};
}
$('example').onclick=$('try').onclick=()=>replace(()=>{load(demo());status('Example only. Try Add arrow to see why the last link would create a loop.')});
$('blank').onclick=()=>replace(()=>load(empty()));
$('open').onclick=()=>replace(()=>post('open'));
$('embed').onclick=()=>embed();
function embed(targetId){
    if($('embed').disabled)return;
    const switching=targetId!==undefined;
    const {bookId,revision,workbook}=context, id=localModel()?.id||'';
    const data=JSON.stringify(doc);
    try{parseModel(data)}
    catch{return status('Cannot save this diagram. Check variable names, positions and column links.','error')}
    const save=()=>{
        if(!context||context.bookId!==bookId||context.revision!==revision||JSON.stringify(doc)!==data)
            return status('The diagram or workbook changed. Check the current selection and save again.','warning');
        const confirmed=confirmedNodes();
        pendingEmbed={bookId,id,data,documentNumber,switching,targetId};renderStorage();
        status((switching?'Updating the diagram in ':'Saving the diagram in ')+workbook+'…');
        post(switching?'update':'embed',{bookId,revision,id,data,verified:confirmed,targetId});
    };
    if(origin&&!id)ask('Save a separate copy?', 'This diagram came from '+origin.workbook+'. Save it in '+workbook+' with that workbook’s other changes?','Save copy',save);
    else save();
}
function onEmbedded(msg){
    const saved=pendingEmbed;
    if(!saved||saved.bookId!==msg.bookId||saved.switching!==(msg.type==='updated'))return;
    pendingEmbed=null;renderStorage();
    if(saved.switching&&(msg.message||!msg.id||saved.id&&msg.id!==saved.id)){
        status(msg.message||'The diagram update could not be confirmed. Your edits are still here.','error');return;
    }
    if(lastBook!==msg.bookId||saved.documentNumber!==documentNumber){
        status(msg.message||'Updated in '+msg.workbook+'. The current diagram was kept.',msg.message?'warning':'');return;
    }
    const entry=msg.library?.models?.find(m=>m.id===(saved.switching?msg.id:msg.library.active));
    if(!entry)return status('The saved diagram was missing from the workbook response. Check the workbook.','error');
    if(context){
        if(context.revision!==msg.revision||context.workbook!==msg.workbook)resetTray();
        context={...context,workbook:msg.workbook,revision:msg.revision,library:msg.library};
        $('book').textContent=msg.workbook;$('book').title=msg.workbook;
    }
    origin={bookId:msg.bookId,workbook:msg.workbook,id:entry.id};
    syncAnchors(entry,saved.data);render();
    if(saved.switching){
        if(changed())return status('The diagram has newer edits. Check them before switching.','warning');
        openChoice(saved.targetId);
        $('modelPick').focus();
        return;
    }
    const missing=doc.nodes.some(needsReview);
    status(msg.message||'Saved in '+msg.workbook+'.'+(changed()?' Later edits are unsaved.':missing?' Review unresolved column links.':''),msg.message||missing?'warning':'');
}
$('save').onclick=()=>{
    const text=JSON.stringify(doc,null,2);
    try{parseModel(text)}
    catch{return status('Cannot save this diagram. Check variable names, positions and column links.','error')}
    pendingSave=JSON.stringify(doc);post('save',{data:text});
};
$('export').onclick=()=>post('svg',{data:new XMLSerializer().serializeToString(draw(true))});
// The picture for a report: the drawing alone with a small margin and its corner at 0 0, as a report's pictures are.
function picture(){
    const root=draw(true),content=document.createElementNS(NS,'g'),paper=root.querySelector('rect'),margin=24;
    for(const child of [...root.children])if(!['title','defs'].includes(child.localName)&&child!==paper)content.append(child);
    root.append(content);
    // The size comes from the layout: the picture is measured in the page and taken out again.
    root.setAttribute('style','position:absolute;visibility:hidden');
    document.body.append(root);
    const box=content.getBBox();
    root.remove();root.removeAttribute('style');
    const w=Math.ceil(box.width)+2*margin,h=Math.ceil(box.height)+2*margin;
    content.setAttribute('transform','translate('+(margin-Math.floor(box.x))+' '+(margin-Math.floor(box.y))+')');
    for(const [k,v] of Object.entries({x:0,y:0,width:w,height:h}))paper.setAttribute(k,v);
    root.setAttribute('viewBox','0 0 '+w+' '+h);root.setAttribute('width',w);root.setAttribute('height',h);
    return new XMLSerializer().serializeToString(root);
}
// One report item: the picture, what the Total effect tab states, and the variables with their worksheet columns.
function reportItem(){
    const caption=n=>({x:'Exposure',y:'Outcome',u:'Unmeasured',other:doc.adjust.includes(n.id)?'Adjusted':'Measured'})[role(n)];
    const pair=doc.exposure&&doc.outcome&&doc.exposure!==doc.outcome;
    const item={title:doc.title.trim()||'Untitled diagram',svg:picture(),exposure:pair?name(doc.exposure):'',outcome:pair?name(doc.outcome):'',sets:[],own:null,notes:[],
        unmeasured:doc.nodes.filter(n=>n.hidden).map(n=>name(n.id)),
        variables:doc.nodes.map(n=>({name:name(n.id),role:caption(n),column:n.link?address(n.link):'',heading:n.link?n.link.heading:'',workbook:n.link?n.link.workbook:'',review:!!needsReview(n)}))};
    const found=analysed();
    if(found.state==='time')item.notes.push('Adjustment was not checked: an arrow runs from '+name(found.conflict[0])+' to '+name(found.conflict[1])+', but '+name(found.conflict[0])+' is later in the time order.');
    else if(found.state==='choose')item.notes.push('Adjustment was not checked: the diagram needs two different measured variables as exposure and outcome.');
    else if(found.state==='failed')item.notes.push('Adjustment could not be checked. '+found.message);
    else{
        const r=found.result;
        item.sets=r.minimal.slice(0,12).map(s=>s.map(name));
        if(!r.minimal.length)item.notes.push(noSet(r));
        item.notes.push(qualifier(r));
        if(doc.adjust.length){const v=verdict(r,doc.adjust);item.own={names:doc.adjust.map(name),title:v.title,why:v.why}}
    }
    const stale=doc.nodes.filter(needsReview);
    if(stale.length)item.notes.push('Column links to review: '+stale.map(n=>name(n.id)).join(', ')+'.');
    return item;
}
$('report').onclick=()=>{
    if($('report').disabled)return;
    let item;
    try{item=reportItem()}
    catch{return status('Cannot add this diagram to a report. Check variable names and positions.','error')}
    reporting=true;renderStorage();
    status('Adding the diagram to a report…');
    post('report',item);
};
$('guide').onclick=()=>$('help').showModal();
$('helpPage').onclick=()=>post('help');
// Save, Save As, Undo and Redo from the main window's menus do what the page's own keys do.
function command(name){
    if(pendingEmbed?.switching||$('confirm').open||$('help').open)return;
    const id=({save:context?.canEmbed?'embed':'save',saveAs:'save',undo:'undo',redo:'redo'})[name];
    if(id)$(id).click();
}
document.addEventListener('keydown',e=>{
    if(pendingEmbed?.switching){e.preventDefault();return}
    if($('confirm').open||$('help').open)return;
    if(e.key==='F1'){e.preventDefault();$('guide').click();return}
    const text=e.target.matches('select,input,textarea');
    if(e.key==='Escape'){selected='';editing=false;clearTool();status();render();return}
    if(e.ctrlKey&&!e.altKey){
        const id=({o:'open',s:e.shiftKey||!context?.canEmbed?'save':'embed',n:'blank',z:e.shiftKey?'redo':'undo',y:'redo'})[e.key.toLowerCase()];
        if(!id||text&&['undo','redo'].includes(id))return;
        e.preventDefault();e.target.blur?.();$(id).click();return;
    }
    if(text)return;
    if(selected&&e.key==='Delete')$('delete').click();
});
bridge.addEventListener('message',event=>{
    const msg=event.data;
    try{
        switch(msg.type){
        case 'context':onContext(msg);break;
        case 'headers':onHeaders(msg);break;
        case 'stale':
            context=null;verified.clear();resetTray();$('reader').hidden=true;
            renderStorage();render();status('The worksheet changed. Read the headings again to review links.','warning');break;
        case 'updated':case 'embedded':onEmbedded(msg);break;
        case 'opened':{
            const d=parseModel(msg.data);
            verified.clear();load(d);
            status('Opened '+msg.name+'.'+(d.nodes.some(n=>n.link)?' Confirm the column links before relying on them.':''));break;
        }
        case 'reported':
            reporting=false;renderStorage();status('Added to '+msg.name+'.');break;
        case 'reportFailed':
            reporting=false;renderStorage();status(msg.message,'error');break;
        case 'command':command(msg.name);break;
        case 'notice':
            status(msg.message,'error');break;
        case 'saved':
            if(msg.kind==='save'&&!origin){checkpoint=pendingSave;dirty()}
            status((msg.kind==='svg'?'Exported ':'Saved ')+msg.name+'.');break;
        case 'error':
            pendingEmbed=null;refreshing=false;reading=false;$('read').disabled=false;renderStorage();status(msg.message,'error');break;
        }
    }catch(e){status(e instanceof SyntaxError?'Invalid diagram file.':e.message,'error')}
});
// Coming back to the editor is when a worksheet change that raised no event would be noticed.
window.addEventListener('focus',()=>post('focus'));
renderStorage();render();post('ready');
})();
