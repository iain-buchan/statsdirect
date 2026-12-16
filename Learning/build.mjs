import {build} from 'esbuild';
import {readFile,access} from 'node:fs/promises';
import {fileURLToPath} from 'node:url';
import path from 'node:path';
import {createHash} from 'node:crypto';
import {verifyUpstream,verifyBundle} from './verify-upstream.mjs';
import {resolveAuthoredTutor,authoredBuildInputs,authoredBuildIsCurrent,assertAuthoredBuildInputsUnchanged,assertConsumedBuildInputsUnchanged,recordAuthoredBuild,promoteBuildOutputs} from './authored-tutor.mjs';
const local=path=>fileURLToPath(new URL(path,import.meta.url));
const learningRoot=local('./'),repoRoot=local('../');
if(process.argv.slice(2).some(arg=>arg!=='--authored-if-needed'))throw Error('Use node Learning/build.mjs [--authored-if-needed].');
const authored=await resolveAuthoredTutor(repoRoot);
if(process.argv.includes('--authored-if-needed')&&!authored){console.log('No authored built-in tutor is selected; checked-in assets are unchanged.');process.exit(0);}
const inputs=await authoredBuildInputs(repoRoot,authored);
if(process.argv.includes('--authored-if-needed')&&await authoredBuildIsCurrent(repoRoot,authored,inputs)){console.log('Authored built-in tutor assets are current ('+authored.manifest.bankVersion+').');process.exit(0);}
// The shared Learning code is the pinned submodule package; its pin, hashes and host contract are checked before every bundle.
const upstream=await verifyUpstream();
const packageRoot=local('./Shared/Learning/');
const lessonAsset=local('../StatsDirectUI/Assets/Learn/lessons.json');
const lessonBytes=authored?Buffer.from(authored.texts['lessons.json']):await readFile(lessonAsset);
const consumed=new Map();
async function readInput(file){
  const bytes=await readFile(file),relative=path.relative(repoRoot,file).replaceAll(path.sep,'/');
  const record={path:relative,sha256:createHash('sha256').update(bytes).digest('hex'),bytes:bytes.length};
  if(consumed.has(relative)&&consumed.get(relative).sha256!==record.sha256)throw Error('A consumed dependency changed while bundling: '+relative);
  consumed.set(relative,record);return bytes;
}
function captureRemainingInputs(b){
  b.onLoad({filter:/\.(?:mjs|cjs|js|json)$/},async({path:file})=>({contents:await readInput(file),loader:file.endsWith('.json')?'json':'js'}));
}
// Keep provider guidance consistent until the shared package includes all three connections.
// Guard each substitution against upstream changes without editing the pinned submodule.
const providerCopy=new Map([
  ['course-ui.mjs',[['The tutor can send relevant extracts to OpenAI with your question.',
                     'The tutor can send relevant extracts to your selected AI provider with your question.']]],
  ['app.mjs',[
    ['to sign in with ChatGPT, analyses, R sessions and email drafts.',
     'to connect to your AI provider, run analyses and R sessions, and draft emails.'],
    ['to sign in through your browser. No API key is needed.', 'to connect to your AI provider.']
  ]],
  ['connection.mjs',[
    ["signedOut:()=>'Choose an AI provider and sign in. Your draft is kept.'",
     "signedOut:p=>p==='Claude'?'Set up your Claude API key in AI Options. Your draft is kept.':p==='Microsoft Copilot'?'Sign in with your Microsoft 365 work or school account. Your draft is kept.':'Choose an AI provider and sign in. Your draft is kept.'"],
    ['restoring:p=>`Checking your saved', "restoring:p=>p==='Claude'?'Checking your saved Claude API key. Your draft is kept.':`Checking your saved"],
    ['offline:p=>`StatsDirect could not reach', "offline:p=>p==='Claude'?'StatsDirect could not reach Claude to check your API key. Your draft is kept. Choose Retry.':`StatsDirect could not reach"]
  ]]
]);
const learning=await build({
  entryPoints:[local('./Shared/Learning/app.mjs')],bundle:true,format:'iife',target:'safari17',
  outfile:local('../StatsDirectUI/Assets/Learn/app.js'),write:false,metafile:true,absWorkingDir:learningRoot,
  plugins:[{name:'windows-learning-host',setup(b){
    // The two imports every host remaps (Learning/Shared/Learning/README.md): the published lessons and the host's bank shim.
    b.onResolve({filter:/^\.\.\/Content\/Learn\/lessons\.json$/},args=>path.resolve(args.importer).startsWith(packageRoot)?{path:authored?.lessonsPath??lessonAsset}:undefined);
    if(authored){
      b.onResolve({filter:/^\.\/bank\.mjs$/},args=>path.resolve(args.importer).startsWith(packageRoot)?{path:authored.bankPath}:undefined);
      b.onLoad({filter:/[\\/]AuthoredTutor[\\/]bank\.mjs$/},()=>({contents:authored.texts['bank.mjs'],loader:'js'}));
      b.onLoad({filter:/[\\/]AuthoredTutor[\\/]lessons\.json$/},()=>({contents:authored.texts['lessons.json'],loader:'json'}));
    }
    b.onLoad({filter:/[\\/]Shared[\\/]Learning[\\/](?:app|course-ui|connection)\.mjs$/},async({path:file})=>{
      const name=path.basename(file);
      let source=(await readInput(file)).toString('utf8');
      for(const [anchor,replacement] of providerCopy.get(name)){
        if(source.split(anchor).length!==2)throw Error(name+' must contain "'+anchor+'" exactly once. Review the Windows AI provider wording.');
        source=source.replace(anchor,replacement);
      }
      providerCopy.delete(name);
      return {contents:source,loader:'js'};
    });
    captureRemainingInputs(b);
  }}]
});
if(providerCopy.size)throw Error('Missing Learning input for Windows AI provider wording: '+[...providerCopy.keys()].join(', '));
const conversation=await build({
  entryPoints:[local('./conversation.mjs')],bundle:true,format:'iife',target:'chrome120',
  outfile:local('../StatsDirectUI/Assets/Tutor/conversation.js'),write:false,metafile:true,absWorkingDir:learningRoot,
  plugins:[{name:'windows-conversation',setup(b){
    // Preserve the Windows transcript's explicit line breaks while sharing the
    // sanitized Markdown, equations and code renderer with Learning. The build
    // stops if the shared file no longer has the one place this patch expects.
    b.onLoad({filter:/[\\/]rich-text\.mjs$/},async({path})=>{
      const source=(await readInput(path)).toString('utf8'),anchor='marked.use({renderer,';
      if(source.split(anchor).length!==2)throw Error('rich-text.mjs must contain "'+anchor+'" exactly once for the transcript\'s line breaks.');
      return {contents:source.replace(anchor,'marked.use({breaks:true,renderer,'),loader:'js'};
    });
    captureRemainingInputs(b);
  }}]
});
const dependencies=new Set();
for(const result of [learning,conversation])for(const name of Object.keys(result.metafile.inputs)){
  const file=path.resolve(learningRoot,name);dependencies.add(path.relative(repoRoot,file));
  if(file.includes(path.sep+'node_modules'+path.sep)){
    for(let parent=path.dirname(file);parent.startsWith(repoRoot);parent=path.dirname(parent)){
      const manifest=path.join(parent,'package.json');
      try{await access(manifest);dependencies.add(path.relative(repoRoot,manifest));await readInput(manifest);}catch(error){if(error.code!=='ENOENT')throw error;}
      if(parent===path.dirname(parent))break;
    }
  }
}
// Frozen authored JSON is separately guarded by its manifest and input hash.
// All other actual module bytes (including vendor sources) are checked here.
// Use the same ordinal order as the persisted dependency fingerprint.
const consumedRecords=[...consumed.values()].sort((a,b)=>a.path<b.path?-1:a.path>b.path?1:0);
const validate=async()=>{
  await assertAuthoredBuildInputsUnchanged(repoRoot,authored,inputs);
  await assertConsumedBuildInputsUnchanged(repoRoot,consumedRecords);
};
await validate();
const replacements=[];
for(const result of [learning,conversation])for(const output of result.outputFiles)
  replacements.push({path:output.path,bytes:Buffer.from(output.text.replace(/\r\n?/g,'\n').replace(/\n/g,'\r\n'))});
if(authored)replacements.push({path:lessonAsset,bytes:lessonBytes});
for(const relative of [...dependencies])if(!consumed.has(relative.replaceAll(path.sep,'/')))dependencies.delete(relative);
await promoteBuildOutputs(replacements,()=>recordAuthoredBuild(repoRoot,authored,inputs,[...dependencies],consumedRecords),validate);
await verifyBundle(local('../StatsDirectUI/Assets/Learn/app.js'),upstream.hostContract);
console.log(authored?'Built authored StatsDirect tutor: '+authored.manifest.lessonCount+' lessons, '+authored.manifest.questionCount+' questions; bank '+authored.manifest.bankVersion+'.':'Built the checked-in upstream Learning and conversation assets.');
