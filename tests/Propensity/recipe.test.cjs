"use strict";
// Propensity Scores and Regression, Continue in R: the recipe that a report's script runs (StatsDirectUI/Propensity/analysis.R)
// against the page's engine.  Weighting: 81 replays (nine models, three target populations, design only or with a continuous
// or binary outcome), with headings and category names written to break out of R text.  Matching: the recipe's pairs,
// inclusion, balance and paired contrasts against MatchIt's record for 24 designs (r/recipe-matching.R), and against MatchIt
// itself when STATSDIRECT_MATCHIT_LIB names an R library that holds it.  Needs R; no browser, no licence.
//   node tests/Propensity/recipe.test.cjs
const assert = require("node:assert/strict");
const fs = require("node:fs"), os = require("node:os");
const path = require("node:path");
const common = require("./common.cjs");
common.engine();
const rows = common.records;
const a = rows.map(r => +r[1]), y = rows.map(r => +r[9]);
const labels = ["Age (training)", "Education", "Race (training)", "Married", "No diploma", "Earnings 1974", "Earnings 1975"];
const interactions = { product:[0,1], group:[0,2], both:[2,3], squareInteraction:[0,3], splineInteraction:[0,3], hostile:[2,3] };
const vars = labels.map((name, i) => {
    const factor = i >= 2 && i <= 4;
    return { name, kind: factor ? "factor" : "linear", values:rows.map(r => factor ? r[i+2] : +r[i+2]) };
});
const run = { stdout: common.runR([path.join(__dirname, "r/recipe-replay.R"), common.csv, common.recipe]) };
assert.match(run.stdout, /rejections\t11\s*$/);
const results = run.stdout.split(/^rejections\t/m)[0].trim().split(/^case\t/m).slice(1);
assert.equal(results.length, 81);
function diagnostics(weights, scores, g) {
    const group = (x, k) => x.filter((u, i) => a[i] === k);
    const v = group(weights, g).sort((x,y) => x-y);
    const score = group(scores, g);
    const other = group(scores, 1-g);
    const low = Math.min(...other), high = Math.max(...other);
    const sum = x => x.reduce((s,x) => s+x,0);
    const quant = p => {
        const j = (v.length-1)*p, lo = Math.floor(j), hi = Math.ceil(j);
        return v[lo] + (j-lo)*(v[hi]-v[lo]);
    };
    return [v.length, sum(v)**2/sum(v.map(x=>x*x)), quant(.5), quant(.95), quant(.99), Math.max(...v),
        Math.min(...score), Math.max(...score), score.filter(x=>x<low||x>high).length];
}
let count = 0, worst = 0;
for (const result of results) {
    const [key, ...lines] = result.trim().split(/\r?\n/);
    const [mode, target, stage] = key.split("\t");
    const data = structuredClone(vars);
    if (["quadratic","squareInteraction"].includes(mode)) data[0].kind = "quadratic";
    if (["spline","splineInteraction"].includes(mode)) data[0].kind = "spline";
    if (mode === "hostile") {
        data[2].name = "Race\"); stop('not data') #\n + «name»";
        const hostile = { black:"NA", hispan:"Q\"); stop('injected') #\n", white:"Z\\`~`+\t#" };
        data[2].values = data[2].values.map(v => hostile[v]);
    }
    const fit = IPW.fit({a, vars:data, target, interaction:interactions[mode] || null});
    const remaining = new Map(lines.map(l => {
        const [label,...parts] = l.split("\t");
        return [label,parts.map(x => x === "NA" ? null : +x)];
    }));
    function compare(label, expected) {
        const actual = remaining.get(label);
        assert.ok(actual,[key,label,...remaining.keys()].join(" "));
        remaining.delete(label);
        assert.equal(actual.length, expected.length);
        expected.forEach((v,i) => {
            if (v === null) assert.equal(actual[i], null);
            else {
                assert.ok(Number.isFinite(actual[i]));
                const err = Math.abs(actual[i]-v)/Math.max(1,Math.abs(v));
                assert.ok(err <= 1e-8,[key,label,i,v,actual[i],err].join(" "));
                worst = Math.max(worst,err);
            }
            count++;
        });
    }
    compare("ps",fit.ps);
    compare("weights",fit.w);
    compare("diagnostics",[1,0].flatMap(g => diagnostics(fit.w,fit.ps,g)));
    for (const row of fit.balance) compare(Buffer.from(row.label,"utf8").toString("hex"),
        ["t0","c0","t1","c1","smd0","smd1"].map(k=>row[k]));
    if (stage !== "design") {
        const fx = IPW.effect(fit,stage==="binary" ? y.map(v=>Number(v>0)) : y);
        compare("effect",["treated","control","diff","se","lo","hi"].map(k=>fx[k]));
    }
    assert.equal(remaining.size,0);
}
console.log("81 report replays with 27 design-only, 27 continuous and 27 binary runs across ATT/ATE/ATO.");
console.log(count + " numeric checks, worst absolute error divided by max(1, |reference|) = " + worst);
console.log("9 plot checks, 9 hostile text replays and 11 invalid inputs rejected.");
const library = process.env.STATSDIRECT_MATCHIT_LIB;
const matched = common.runR([path.join(__dirname, "r/recipe-matching.R"), common.csv, common.recipe,
    path.join(__dirname, "fixtures/matching-reference.txt"), ...(library ? [library] : [])]).trim().split(/\r?\n/).at(-1);
assert.match(matched, /^72 R replays passed, 3189 pairs/);
console.log(matched);
const stability = common.runR([path.join(__dirname,"r/recipe-stability.R"), common.recipe]).trim();
assert.match(stability, /6 shift comparisons passed/);
assert.match(stability, /Reviewed pairs recognised in any row order, 3 real changes reported/);
console.log(stability);
// Scores that are equal in theory. Rounding makes them differ in their last digits, not in the same way on the page and in R, and
// must decide no pair: flat designs, a category with the same share of treated people as another, and two categorical covariates.
{
    let seed = 20261224;
    const random = () => { seed = (seed + 0x6D2B79F5) | 0; let t = Math.imul(seed ^ seed >>> 15, 1 | seed); t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t; return ((t ^ t >>> 14) >>> 0) / 4294967296; };
    const whole = (low, high) => low + Math.floor(random() * (high - low + 1));
    const shuffled = x => { for (let i = x.length - 1; i > 0; --i) { const j = whole(0, i); [x[i], x[j]] = [x[j], x[i]]; } return x; };
    const studies = [];
    for (let i = 0; i < 60; ++i) {   // every level of the covariate has one treated person to so many controls
        const levels = whole(3, 18), controls = whole(1, 3), people = [];
        for (let v = 1; v <= levels; ++v) for (let k = 0; k <= controls; ++k) people.push([k ? 0 : 1, String(v)]);
        studies.push(["flat " + i, [i % 2 ? "factor" : "linear"], shuffled(people)]);
    }
    for (let i = 0; i < 150; ++i) {   // the first two levels have the same share of treated people, 1 in 3, in different numbers
        const people = [], levels = whole(3, 7);
        for (let v = 1; v <= levels; ++v) {
            const n = v < 3 ? 3 * whole(2, 9) : whole(6, 30), t = v < 3 ? n / 3 : whole(1, n - 1);
            for (let k = 0; k < n; ++k) people.push([k < t ? 1 : 0, "level " + v]);
        }
        studies.push(["one category " + i, ["factor"], shuffled(people)]);
    }
    for (let i = 0; i < 60; ++i) studies.push(["two categories " + i, ["factor", "factor"], Array.from({ length: whole(60, 160) }, () => [random() < .35 ? 1 : 0, "a" + whole(1, 3), "b" + whole(1, 4)])]);
    const lines = [];
    for (const [name, kinds, people] of studies) for (const caliper of [null, .2]) {
        const order = lines.length % 4 < 2 ? "largest" : "data";
        let made;
        try {
            const fit = IPW.fit({ a: people.map(p => p[0]), vars: kinds.map((kind, k) => ({ name: "X " + (k + 1), kind, values: people.map(p => kind === "factor" ? p[k + 1] : +p[k + 1]) })), target: "ATT", matching: { order, caliper } });
            made = fit.matching.pairs.map(([i, j]) => (i + 1) + "-" + (j + 1)).join(",");
        } catch (e) {
            if (!/no usable width/.test(e.message)) throw e;
            made = "refused";
        }
        lines.push([name, order, caliper ?? "none", people.map(p => p[0]).join(","), kinds.map((kind, k) => kind + "=" + people.map(p => p[k + 1]).join(",")).join("|"), made].join("\t"));
    }
    const folder = fs.mkdtempSync(path.join(os.tmpdir(), "sd-propensity-ties-"));
    try {
        fs.writeFileSync(path.join(folder, "designs.txt"), lines.join("\n") + "\n");
        const ties = common.runR([path.join(__dirname, "r/recipe-ties.R"), common.recipe, path.join(folder, "designs.txt")]).trim();
        console.log(ties);
        assert.match(ties, /^540 designs with scores equal in theory, \d+ pairs, \d+ calipers refused, 0 differ$/);
    } finally { fs.rmSync(folder, { recursive: true, force: true }); }
}
console.log("PASS recipe: " + (count + 29 + 72 + 78 + 6 + 540) + " checks" + (library ? ", MatchIt run afresh" : ", MatchIt as recorded"));
