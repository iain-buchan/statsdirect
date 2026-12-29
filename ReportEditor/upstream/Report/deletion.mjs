import {currentRange,segments,deletePiece,inWords,keepLine,lineOf,selectRange,entryRange,clampSelection} from './transfer.mjs';
import {region,entries,entryOf,entryById,entrySelector,field,elementOf,emptyNotice} from './region.mjs';

let host,anchor=null;

// What is immediately next to a caret: a picture (`media`), a line break (`br`), or any text or other protected content (`stop`). The walk
// crosses results: the report is one region, and a picture at the start of the next result is the next thing after the end of this one.
function beside(range,backward) {
  const root=region();if(!root||!root.contains(range.startContainer))return null;
  let node=range.startContainer,offset=range.startOffset;
  if(node.nodeType===Node.TEXT_NODE&&(backward?offset>0:offset<node.length))return null;
  let candidate=node.nodeType===Node.ELEMENT_NODE?node.childNodes[backward?offset-1:offset]:null;
  function edge(n) {
    if(n.nodeType===Node.TEXT_NODE) {
      if(n.textContent.trim())return {stop:true};
      // Source newlines between block elements have no rendered width. A real
      // space (including preformatted whitespace) still belongs to text editing.
      const text=document.createRange();text.selectNodeContents(n);
      return [...text.getClientRects()].some(rect=>rect.width>0&&rect.height>0)?{stop:true}:null;
    }
    if(n.nodeType!==Node.ELEMENT_NODE)return null;
    if(n.matches('.report-media'))return n.hidden?{stop:true}:{media:n};
    if(n.matches('br[data-report-caret]'))return null; // It holds the row of deleted text open and is not content.
    if(n.matches('br'))return {br:n};
    if(n.matches('.report-links,details,.report-import-warning,[contenteditable="false"]'))return {stop:true};
    for(const child of backward?[...n.childNodes].reverse():n.childNodes){const found=edge(child);if(found)return found;}
    return null;
  }
  if(candidate){const found=edge(candidate);if(found)return found;node=candidate;}
  while(node!==root) {
    const sibling=backward?node.previousSibling:node.nextSibling;
    if(sibling){const found=edge(sibling);if(found)return found;node=sibling;}
    else node=node.parentNode;
  }
  return null;
}
// What Delete or Backspace takes away beside a picture: the picture as a unit. A line break between the caret and the picture goes first,
// and alone: with an empty line, the line. The browser took the picture with it and pulled up the line after the picture. Null leaves the
// key to the browser.
function unitBeside(range,backward) {
  const {media,br}=beside(range,backward)||{};if(!br)return media||null;
  const beyond=document.createRange(),cell=node=>node.closest('td,th');
  if(backward)beyond.setStartBefore(br);else beyond.setStartAfter(br);
  beyond.collapse(true);
  const next=beside(beyond,backward)?.media;if(!next||cell(next)!==cell(br))return null;
  let unit=br;
  const blank=n=>!n.textContent.trim()&&!n.matches?.('br,img,svg,table,hr')&&!n.querySelector?.('br,img,svg,table,hr');
  for(let line=br.parentElement;!line.matches(entrySelector+',td,th')&&[...line.childNodes].every(n=>n===unit||blank(n));line=line.parentElement)unit=line;
  return unit;
}
function wholeEntry({entry,range}) {
  const all=document.createRange();all.selectNodeContents(entry);
  return range.compareBoundaryPoints(Range.START_TO_START,all)<=0&&range.compareBoundaryPoints(Range.END_TO_END,all)>=0;
}
// With `line`, Return over whole results: they go in the same way, and an empty paragraph with the caret in it takes their place, at
// the end of the result before them, else at the start of the one after them. The browser's own command would leave that paragraph,
// and what is typed next, outside every result. A selection that begins inside a result is left to the browser.
function removeSelection(range,backward,line=false) {
  if(!range||line&&range.collapsed)return false;
  let stay=null; // A caret in the text before a line break stays there.
  if(range.collapsed) {
    const unit=unitBeside(range,backward);if(!unit)return false;
    if(!unit.matches('.report-media')&&range.startContainer.nodeType===Node.TEXT_NODE&&!unit.contains(range.startContainer))stay=range.cloneRange();
    range=document.createRange();range.selectNode(unit);
  }
  const pieces=segments(range);if(!pieces.length)return false;
  const removed=pieces.filter(wholeEntry),partial=pieces.filter(p=>!removed.includes(p));
  if(line&&removed[0]!==pieces[0])return false;
  const original=entries(),position=original.indexOf(pieces[0].entry);
  const beside=line?original[position-1]||original.find((entry,i)=>i>position&&!removed.some(p=>p.entry===entry)):null;
  const touched=[...new Set([...partial.map(p=>p.entry),...(beside?[beside]:[])])];
  const before=new Map([...pieces.map(p=>p.entry),...touched].map(entry=>[entry,host.serialize(entry)]));
  const encoder=new TextEncoder();
  // Keep this transaction within the same budget as rich cut/paste and undo.
  if([...before.values()].reduce((n,html)=>n+encoder.encode(html).length*2,0)>60_000_000) {
    host.post({action:'transferNotice',text:'This deletion is too large to keep in Undo. Select fewer report sections.'});return true;
  }
  const first=pieces[0],words=inWords(first.range),caret=stay||first.range.cloneRange(),end=lineOf(caret.endContainer);caret.collapse(true);
  host.releaseRow();
  for(const piece of [...partial].reverse())deletePiece(piece);
  if(beside) {
    const paragraph=document.createElement('p');paragraph.append(document.createElement('br'));
    if(position>0)beside.append(paragraph);else beside.prepend(paragraph);
    caret.selectNodeContents(paragraph);caret.collapse(true);
  }
  else if(!removed.includes(first)) {
    // A selection that began with a chart leaves the caret between two lines: it goes to the line where the selection ended.
    if(!first.entry.contains(lineOf(caret.startContainer))&&first.entry.contains(end)){caret.selectNodeContents(end);caret.collapse(true);}
    keepLine(first.entry,caret,words);selectRange(caret); // The line kept for the caret would go without it.
  }
  host.protect();
  const edits=touched.map(entry=>({entry,id:entry.dataset.resultId,html:host.serialize(entry)})).filter(e=>e.html!==before.get(e.entry)).map(({id,html})=>({id,html}));
  for(const {entry} of removed){host.detach(entry);entry.remove();}
  host.heard(touched,removed.map(p=>p.entry));
  if(edits.length||removed.length)host.post({action:'editBodies',edits,remove:removed.map(p=>p.entry.dataset.resultId)});
  const notice=emptyNotice();if(notice)notice.hidden=entries().length>0;
  if(beside||first.entry.isConnected)selectRange(caret);
  else {
    const remaining=entries(),target=remaining[Math.min(position,remaining.length-1)];
    if(target){const next=document.createRange(),start=position<remaining.length;next.selectNodeContents(target);next.collapse(start);selectRange(next);host.meant(target,!start);}
    else region()?.focus({preventScroll:true});
  }
  host.remember();return true;
}
export const lineForResults=()=>removeSelection(clampSelection(currentRange()),false,true);
export const takeOut=range=>removeSelection(range,false);
export function selectAllResults() {
  const list=entries();if(!list.length)return false;
  selectRange(entryRange(list[0],list.at(-1)));anchor=list[0].dataset.resultId;return true;
}
// A result selected as a unit, as a click on its heading selects it.
export function selectResult(id) {
  const entry=entryById(id);if(!entry)return false;
  selectRange(entryRange(entry,entry));anchor=id;return true;
}
export function installDeletion(options) {
  host=options;
  document.addEventListener('click',event=>{
    if(!host.isEditing()||field(event.target)||event.target.closest('.report-controls,.report-media'))return;
    const heading=event.target.closest('h1,h2,h3,h4,h5,h6'),entry=entryOf(heading);
    if(!entry||heading!==entry.querySelector('h1,h2,h3,h4,h5,h6'))return;
    const list=entries(),start=event.shiftKey?list.find(e=>e.dataset.resultId===anchor):null;
    const ends=[start||entry,entry].sort((a,b)=>list.indexOf(a)-list.indexOf(b));
    selectRange(entryRange(ends[0],ends[1]));if(!start)anchor=entry.dataset.resultId;
  });
  // Select all, anywhere on the page but in a field, selects every result: a
  // selection that took the toolbar as well would be copied as raw markup.
  document.addEventListener('keydown',event=>{
    if(event.defaultPrevented||event.isComposing||!host.isEditing()||field(event.target))return;
    if((event.metaKey||event.ctrlKey)&&!event.altKey&&event.key.toLowerCase()==='a'){event.preventDefault();selectAllResults();}
  },true);
  document.addEventListener('keydown',event=>{
    if(event.defaultPrevented||event.isComposing||!host.isEditing()||field(event.target)||!region()?.contains(event.target))return;
    if(!['Backspace','Delete'].includes(event.key))return;
    const range=currentRange();
    if(range?.collapsed&&(event.metaKey||event.ctrlKey||event.altKey))return;
    if(removeSelection(range,event.key==='Backspace'))event.preventDefault();
  });
  // Also covers WebKit's contextual Delete, accessibility editing actions and Ctrl (Option on Mac) with either key, which delete a word.
  document.addEventListener('beforeinput',event=>{
    if(event.defaultPrevented||event.isComposing||!host.isEditing()||field(event.target)||!region()?.contains(event.target))return;
    if(/^delete(Content|Word)(Backward|Forward)$|^deleteByCut$/.test(event.inputType)&&
       removeSelection(clampSelection(currentRange()),event.inputType.endsWith('Backward')))event.preventDefault();
  });
}
