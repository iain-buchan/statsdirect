"use strict";
// Propensity Scores and Regression, weighting: the page's engine (StatsDirectUI/Propensity/engine.js) against an independent
// calculation in base R (r/weighting-oracle.R) for 21 designs of the LaLonde teaching data: every probability and weight,
// both effective sample sizes, every balance row, and the contrast with its joint sandwich standard error and interval.
// Then the inputs the engine must refuse.  Needs R (see common.cjs); no browser, no licence, no packages.
//   node tests/Propensity/weighting.test.cjs
const assert = require('node:assert/strict');
const path = require('node:path');
const common = require('./common.cjs');
common.engine();
const data = common.records;
assert.equal(data.length, 614);
const a = data.map(row => +row[1]), y = data.map(row => +row[9]);
const names = ['Age (training)', 'Education', 'Race', 'Married', 'No diploma', 'Earnings 1974', 'Earnings 1975'];
const vars = names.map((name, i) => {
    const factor = i >= 2 && i <= 4;
    return { name, kind: factor ? 'factor' : 'linear', values: data.map(row => factor ? row[i + 2] : +row[i + 2]) };
});
const base = { a, vars, target: 'ATT', interaction: null };
const oracle = { stdout: common.runR([path.join(__dirname, 'r/weighting-oracle.R'), common.csv]) };
const interactions = { product: [0, 1], group: [0, 2], both: [2, 3], mixed: [0, 3] };
function design(model, target) {
    const cfg = structuredClone(base);
    cfg.target = target;
    cfg.interaction = interactions[model] || null;
    cfg.vars[0].kind = model === 'mixed' || model === 'spline' ? 'spline' : model === 'quadratic' ? 'quadratic' : 'linear';
    return IPW.fit(cfg);
}
const sum = x => x.reduce((s, v) => s + v, 0);
const ess = w => sum(w) ** 2 / sum(w.map(v => v * v));
const estimates = effect => ['treated', 'control', 'diff', 'se', 'lo', 'hi'].map(key => effect[key]);
const metrics = row => ['t0', 'c0', 't1', 'c1', 'smd0', 'smd1'].map(key => row[key]);
let checks = 0, cases = 0, contrasts = 0, balances = 0, extra = 0;
const worst = {};
function compare(group, key, observed, expected, tol = 1e-8) {
    assert.equal(observed.length, expected.length, group + ' ' + key + ' length');
    observed.forEach((x, i) => {
        const y = expected[i], err = Math.abs(x - y) / Math.max(1, Math.abs(y));
        assert.ok(Number.isFinite(x) && err <= tol, [group, key, i, x, y, err].join(' '));
        worst[group] = Math.max(err, worst[group] || 0);
        ++checks;
    });
}
const groups = oracle.stdout.trim().split(/^case\t/m).slice(1);
for (const block of groups) {
    const [head, ...lines] = block.trim().split(/\r?\n/);
    const [model, target] = head.split('\t');
    const fit = design(model, target);
    const expected = new Map(lines.map(line => {
        const [key, ...values] = line.split('\t');
        return [key.replaceAll('*', '×').replaceAll('^2', '²'), values.map(Number)];
    }));
    assert.equal(expected.size, fit.balance.length + 6);
    compare('parameters', head, [fit.parameters], expected.get('p'));
    compare('probabilities', head, fit.ps, expected.get('ps'));
    compare('weights', head, fit.w, expected.get('w'));
    compare('ess', head, [0, 1].map(g => ess(fit.w.filter((v, i) => g === a[i]))), expected.get('ess'));
    compare('continuous', head, estimates(IPW.effect(fit, y)), expected.get('continuous'));
    compare('binary', head, estimates(IPW.effect(fit, y.map(v => Number(v > 0)))), expected.get('binary'));
    contrasts += 2;
    for (const row of fit.balance) {
        assert.ok(expected.has(row.label), row.label);
        compare('balance', head + ' ' + row.label, metrics(row), expected.get(row.label));
        ++balances;
    }
    ++cases;
}
assert.equal(cases, 21);
console.log([cases + ' R fits', contrasts + ' outcome comparisons including joint SE / CI',
    balances + ' balance rows', checks + ' numeric comparisons'].join(', ') + '.');
console.log('Maximum absolute error divided by max(1, |reference|)', worst);

function rejects(fn, pattern) { assert.throws(fn, pattern); ++extra; }
function test(cond, name) { assert.ok(cond, name); ++extra; }
function rejectFit(item, pattern) { rejects(() => IPW.fit({ ...base, ...item }), pattern); }
const x = (values, kind = 'linear', name = 'X') => ({ name, values, kind });
rejectFit({ a: [0, 2, 1, 0, 1] }, /two-group/);
rejectFit({ a: [1, 0, 0, 0, 0] }, /at least two/);
rejectFit({ a: [] }, /at least two/);
rejectFit({ vars: [] }, /baseline variable/);
rejectFit({ target: 'ATC' }, /target/);
rejectFit({ interaction: [1, 1] }, /two different/);
rejectFit({ interaction: [0, 22] }, /two different/);
rejectFit({ vars: [x(a, 'spline')] }, /knots/);
rejectFit({ vars: [x(a, 'unsupported')] }, /model term/);
rejectFit({ vars: [x(a)] }, /separate|converge/);
rejectFit({ vars: [x(a.map((v, i) => i % 3 ? v : .5))] }, /separate|converge/);
rejectFit({ vars: [x(a.map(String), 'factor')] }, /one group/);
rejectFit({ vars: [x(a.map(() => 'absent'), 'factor')] }, /one category/);
rejectFit({ vars: [x(a.map((_, i) => String(i)), 'factor')] }, /25 categories/);
rejectFit({ vars: [x(a.map(() => ''), 'factor')] }, /blank/);
rejectFit({ vars: [x(a.map(() => 1))] }, /variation/);
rejectFit({ vars: [x(a.map(() => NaN))] }, /finite/);
rejectFit({ vars: [x(a.slice(1))] }, /finite/);
rejectFit({ vars: [vars[0], vars[0]] }, /distinct/);
rejectFit({ vars: [vars[0], x(vars[0].values.map(v => v * 10 + 22))] }, /collinear/);
rejectFit({ vars: Array.from({ length: 60 }, (_, i) => x(a, 'linear', String(i))) }, /60 coefficients/);
const fit = IPW.fit(base);
rejects(() => IPW.effect({}, y), /Refit/);
rejects(() => IPW.effect(fit, a), /variation/);
rejects(() => IPW.effect(fit, y.slice(1)), /per analysis/);
rejects(() => IPW.effect(fit, [Infinity, ...y.slice(1)]), /finite/);
test(fit.warnings.some(w => w.includes('0.01')), 'extreme PS');
test(fit.references.map(r => r.level).join() === 'black,0,0', 'factor references');
test(design('spline', 'ATT').knots[0].values.length === 2, 'spline knots');
const sparse = IPW.fit({ a: [0, 1, 0, 1, 0, 1], vars: [x(['a', 'b', 'b', 'a', 'a', 'a'], 'factor')], target: 'ATE' });
test(sparse.warnings.some(w => w.includes('five')), 'sparse warning');
test(sparse.warnings.some(w => w.includes('overfitting')), 'overfit warning');
test(sparse.balance.length === 2, 'both levels displayed');
test(sparse.ps.every(v => v === .5), 'constant score allowed');
const dual = IPW.fit({ a: [1,1,1,1,1,0,0,0,0,0], vars: [x([26,30,31,29,28,23,27,29,30,31], 'linear', 'Age (training)')], target: 'ATT' });
test(dual.balance[1].smd0 === null && dual.balance[1].smd1 === null, 'undefined scale');
const result = estimates(IPW.effect(fit, y));
fit.w.fill(0); fit.ps.fill(0);
assert.deepEqual(estimates(IPW.effect(fit, y)), result);
++extra;
console.log(extra + ' further validation, failure and state checks passed.');
// Subtraction of large displayed means can hide a balance warning.
{
    const i=Array.from({length:13},(_,k)=>k), a=i.map(k=>+(k%3===1||k%7===2));
    const inspect=offset=>IPW.fit({a,target:"ATT",
        vars:[{name:"x",kind:"linear",values:i.map(k=>offset+k%3)}]}).balance[0];
    const ordinary=inspect(0), shifted=inspect(9e14);
    assert.ok(Math.abs(ordinary.smd1+0.10240012)<1e-7);
    for (const k of ["smd0","smd1","diff0","diff1"])
        assert.ok(Math.abs(ordinary[k]-shifted[k])<1e-11,k);
    assert.ok(Math.abs(shifted.smd1)>.1 && shifted.diff1<0);
    console.log("PASS 6 checks on balance and the 0.10 threshold after a large shift.");
}
// The weighted regression and sandwich interval use a common outcome origin.
for (const target of ["ATT","ATE","ATO"]) {
    const a=Array.from({length:4000},(_,i)=>+(i<2000));
    const model=IPW.fit({a,target,vars:[{name:"index",kind:"linear",values:a.map((_,i)=>1+i%1000)}]});
    const y=a.map((v,i)=>v+2*((i+1)%2));
    const reference=IPW.effect(model,y), shifted=IPW.effect(model,y.map(v=>v+5e14));
    assert.ok(Math.abs(shifted.diff-1)<1e-10);
    for(const k of ["diff","se","lo","hi"]) assert.ok(Math.abs(shifted[k]-reference[k])<1e-10);
}
console.log('PASS weighting: ' + (checks + extra + 6 + 15) + ' checks');
