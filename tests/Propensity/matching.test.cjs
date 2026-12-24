"use strict";
// Propensity Scores and Regression, matching: the page's engine against MatchIt (nearest neighbour, one control per treated
// person, without replacement) for 92 designs: 24 of the LaLonde teaching data and 68 small samples with tied scores and
// too few controls.  Every pair, every inclusion indicator, the caliper width, every balance row before and after matching
// and the paired contrast with its interval.  Then the designs the engine must refuse.
//
// MatchIt's results are recorded in fixtures/matching-reference.txt (MatchIt 4.8.2, R 4.6.2; r/matching-reference.R), so the
// comparison runs with node alone.  With STATSDIRECT_MATCHIT_LIB naming an R library that holds MatchIt, MatchIt is run
// afresh: its results must equal the record, and the fitted probabilities are compared as well.  --record rewrites the record.
//   node tests/Propensity/matching.test.cjs
const fs = require("node:fs");
const path = require("node:path");
const assert = require("node:assert/strict");
const common = require("./common.cjs");
common.engine();
const fixture = path.join(__dirname, "fixtures/matching-reference.txt");
const library = process.env.STATSDIRECT_MATCHIT_LIB;
const run = { stdout: fs.existsSync(fixture) ? fs.readFileSync(fixture, "utf8") : "" };
if (library) {
    const fresh = common.runR([path.join(__dirname, "r/matching-reference.R"), common.csv, library]);
    const kept = fresh.split(/\r?\n/).filter(line => line && !line.startsWith("ps\t")).join("\n") + "\n";
    if (process.argv.includes("--record")) { fs.writeFileSync(fixture, kept); console.log("recorded " + path.basename(fixture)); }
    else {
        // The whole numbers (pairs, inclusion, samples) must be the same text; the other numbers the same to nine figures.
        const was = run.stdout.trim().split(/\r?\n/), now = kept.trim().split(/\r?\n/);
        assert.equal(now.length, was.length, "MatchIt now gives a different number of result lines than the record");
        now.forEach((line, i) => {
            const [name, values = ""] = line.split("\t"), [oldName, oldValues = ""] = was[i].split("\t");
            assert.equal(name, oldName, "line " + (i + 1));
            if (name === "version") return;
            if (["case", "treated", "control", "inclusion", "a", "x"].includes(name)) return assert.equal(values, oldValues, name + " at line " + (i + 1));
            const a = values.split(",").map(Number), b = oldValues.split(",").map(Number);
            assert.equal(a.length, b.length, name + " at line " + (i + 1));
            a.forEach((v, k) => assert.ok(Math.abs(v - b[k]) <= 1e-9 * Math.max(1, Math.abs(b[k])), name + " at line " + (i + 1)));
        });
        console.log("MatchIt run afresh equals the record (" + now.length + " lines)");
    }
    run.stdout = fresh;
}
assert.ok(run.stdout, "fixtures/matching-reference.txt is missing");
const cases = [], critical = [];
let current;
for(const line of run.stdout.trim().split(/\r?\n/)){
    const [name,values]=line.split("\t");
    if(name==="version"){ console.log(values); continue; }
    if(name==="case"){
        const [kind,order,cal]=values.split(",");
        current={kind,order,caliper:Number(cal)||null};
        cases.push(current); continue;
    }
    if(name==="critical"){ critical.push(values.split(",").map(Number));continue; }
    current[name]=values.split(",").map(Number);
}
assert.equal(cases.length,92);
assert.equal(critical.length,13);
const records=common.records;
const a=records.map(r=>+r[1]), y=records.map(r=>+r[9]);
function design(kind,order,caliper){
    const vars=["Age (training)","Education","Race (training)","Married","No diploma","Earnings 1974","Earnings 1975"].map((name,i)=>{
        const category=i>=2&&i<=4;
        return {name,kind:category?"factor":i===0&&kind!=="interaction"?kind:"linear",
            values:records.map(r=>category?r[i+2]:+r[i+2])};
    });
    return {a,vars,target:"ATT",interaction:kind==="interaction"?[0,1]:null,matching:{order,caliper}};
}
const fields={
    "Age (training)":"age","Age (training)²":"I(age^2)","Under 25":"I(age < 25)TRUE",
    "Education":"educ","Age (training) × Education":"I(age * educ)",
    "Race (training) = black":"raceblack","Race (training) = hispan":"racehispan",
    "Race (training) = white":"racewhite","Married = 1":"married","No diploma = 1":"nodegree",
    "Married = 0":"married","No diploma = 0":"nodegree","Earnings 1974":"re74","Earnings 1975":"re75"
};
const worst={};let comparisons=0,matched=0,balance=0,contrasts=0,caseName="";
function compare(kind,value,reference,tol=1e-8) {
    const error=Math.abs(value-reference)/Math.max(Math.abs(reference),1);
    ++comparisons;
    worst[kind]=Math.max(worst[kind]||0,error);
    assert.ok(Number.isFinite(value) && error<tol,caseName+" "+kind+" "+value+" vs "+reference+" ("+error+")");
}
for(const d of cases){
    const {kind,order,caliper}=d;
    caseName=[kind,order,caliper||"uncalipered"].join("/");
    const specification=d.x?{a:d.a,vars:[{name:"x",kind:"linear",values:d.x}],target:"ATT",matching:{order,caliper}}:
        design(kind,order,caliper);
    const fit=IPW.fit(specification),pairs=fit.matching.pairs;
    assert.equal(pairs.length,d.treated.length,caseName);
    pairs.forEach(([i,j],k)=>{
        assert.equal(i,d.treated[k],caseName+" at "+k+" treated");
        assert.equal(j,d.control[k],caseName+" treated "+i+" at "+k+" control");
        ++matched;
    });
    assert.deepEqual(fit.w,d.inclusion,caseName+" inclusion");
    if(caliper) compare("width",fit.matching.width,d.width[0],1e-7);
    else assert.equal(fit.matching.width,null);
    if(d.x) continue;
    if(d.ps) fit.ps.forEach((p,i)=>compare("probability",p,d.ps[i],1e-7));
    assert.equal(fit.balance.length,12+Number(kind==="quadratic"||kind==="interaction"));
    for(const b of fit.balance){
        const row=d[fields[b.label]];
        assert.ok(row,b.label);
        const expected=b.label.endsWith(" = 0")?row.map((x,i)=>i%3===2?-x:1-x):row;
        [b.t0,b.c0,b.smd0,b.t1,b.c1,b.smd1].forEach((x,i)=>compare("balance",x,expected[i],1e-11));
        ++balance;
    }
    for(const label of ["continuous","binary"]){
        const values=label==="binary"?y.map(v=>+(v>0)):y;
        const e=IPW.effect(fit,values);
        [e.treated,e.control,e.diff,e.se,e.lo,e.hi,e.nDiscordant].forEach((v,i)=>compare(label,v,d[label][i],1e-10));
        ++contrasts;
    }
    if(kind==="linear" && caliper!==.05)console.log(caseName,pairs.length,IPW.effect(fit,y).diff.toFixed(5));
}
console.log(cases.length+" matched designs; "+matched+" exact pairs, all inclusion indicators, "+balance+" before/after balance rows and "+contrasts+" paired effects.");
// Paired critical values, computed through the public effect interface over
// independently generated groups with identical covariate distributions.
for(const [n,q] of critical){
    caseName="critical n="+n;
    const a=Array.from({length:n*2},(_,i)=>i%2);
    const x=a.map((v,i)=>Math.floor(i/2));
    const fit=IPW.fit({a,vars:[{name:"index",kind:"linear",values:x}],target:"ATT",matching:{order:"largest",caliper:null}});
    const e=IPW.effect(fit,a.map((v,i)=>x[i]*v));
    compare("critical",(e.hi-e.diff)/e.se,q,1e-9);
}
console.log(comparisons+" numeric comparisons, worst absolute error / max(1, |reference|)",worst);
const small=(values,caliper=.03)=>({a:[1,1,1,1,0,0,0,0],vars:[{kind:"linear",name:"x",values}],
    target:"ATT",matching:{order:"largest",caliper}});
const one=IPW.fit(small([1,4,7,10,1,3,6,11]));
assert.deepEqual(one.matching.pairs,[[0,4]]);
assert.match(one.warnings.join(" "),/Only one pair/);
assert.throws(()=>IPW.effect(one,Array(8).fill(1)),/at least two pairs/);
assert.throws(()=>IPW.fit(small([1,4,7,10,0,3,6,11])),/No pairs/);
assert.throws(()=>IPW.fit(small([1,4,7,10,1,4,7,10])),/no usable width/);
for (const k of [0,-1,NaN,Infinity,"0.2"]) assert.throws(()=>IPW.fit(design("linear","data",k)),/positive caliper/);
for (const target of ["ATE","ATO"]) assert.throws(()=>IPW.fit({...design("linear","data",null),target}),/ATT/);
assert.throws(()=>IPW.fit(design("linear","bad",null)),/order/);
const full=IPW.fit(design("linear","largest",.2));
assert.throws(()=>IPW.effect(full,a),/variation/);
assert.throws(()=>IPW.effect(full,y.slice(1)),/finite number/);
const original=IPW.effect(full,y);
const altered=y.map((v,i)=>full.w[i]?v:9999999);
assert.deepEqual(IPW.effect(full,altered),original);
full.matching.pairs[0][0]=42;
full.w.fill(0);
assert.deepEqual(IPW.effect(full,y),original);
console.log("17 design validation, failure, exclusion and state checks passed.");
// Constant scores must not create a nonzero SD caliper by round-off.
let controls = 0;
for (const n of [16,17,18]) for(const order of ["largest","data"])
for(const kind of ["linear","factor"]) for(const blocked of [true,false]) for(const reverse of [false,true]) {
    const ids=Array.from({length:3*n},(_,i)=>i);
    if(!blocked) ids.sort((a,b)=>a%n-b%n);
    if(reverse) ids.reverse();
    const x=ids.map(i=>1+i%n), a=ids.map(i=>+(i<n));
    const design=caliper=>({a,vars:[{name:"index",kind,values:kind==="factor" ? x.map(String) : x}],
        target:"ATT",matching:{order,caliper}});
    assert.throws(()=>IPW.fit(design(.2)), /no usable width/);
    assert.equal(IPW.fit(design(null)).matching.pairs.length,n);
    x[ids.indexOf(n)]=n;
    assert.ok(IPW.fit(design(.2)).matching.width>1e-6);
    controls+=3;
}
console.log("PASS "+controls+" constant-score and positive-width controls.");
console.log("PASS matching: " + (comparisons + matched + 17 + controls) + " checks" + (library ? ", MatchIt run afresh" : ", MatchIt as recorded"));
