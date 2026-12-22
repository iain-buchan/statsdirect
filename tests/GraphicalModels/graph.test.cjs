"use strict";
// Run with Node. Default requires the saved DAGitty reference results.
// --local omits that step. --exhaustive also checks every labelled five-node DAG.
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const api = require("../../StatsDirectUI/GraphicalModels/graph.js");
const { analyse, findCycle, loop } = api;
const json = file => JSON.parse(fs.readFileSync(file, "utf8").replace(/^\uFEFF/, ""));
const pairs = arrows => arrows.map(s => Array.from(s));
const canonical = sets => sets.map(z => JSON.stringify(z.slice().sort())).sort();
const args = process.argv.slice(2);

function checkCycle(cycle, edges) {
    assert.ok(cycle.length >= 2);
    assert.equal(cycle[0], cycle.at(-1));
    assert.equal(new Set(cycle).size, cycle.length - 1);
    cycle.slice(1).forEach((v, i) => assert.ok(edges.some(([a, b]) => a === cycle[i] && b === v)));
}

function fixtures() {
    const data = json(path.resolve(__dirname, "fixtures/design-cases.json"));
    const { nodes, exposure, outcome } = data;
    for (const example of data.cases) {
        const edges = pairs(example.arrows);
        const test = z => analyse(nodes, edges, exposure, outcome, example.unmeasured, z);
        assert.equal(findCycle(nodes, edges), null);
        if (example.attempt) assert.deepEqual(loop(edges, ...example.attempt), example.cycle);
        assert.equal(test([]).complete, true);
        assert.deepEqual(canonical(test([]).minimal), canonical(example.minimal), example.example);
        for (const z of example.accepted || []) assert.equal(test(z).ok, true, example.example);
        for (const z of example.rejected || []) assert.equal(test(z).ok, false, example.example);
    }
    console.log("Design fixtures passed", data.cases.length);
}

function local() {
    const ids = [..."ABCDE"];
    const study = pairs(["AB", "AD", "BC", "CD", "BE", "DE"]);
    const trial = (z, latent = []) => analyse(ids, study, "B", "D", latent, z);
    assert.deepEqual(trial([]).open, ["B", "A", "D"]);
    assert.deepEqual(trial(["A", "E"]).colliders, ["E"]);
    assert.deepEqual(trial(["A", "E"]).open, ["B", "E", "D"]);
    assert.equal(trial(["A", "C"]).bad, "C");
    assert.deepEqual(trial(["A", "C"]).directed, ["B", "C", "D"]);
    assert.deepEqual(trial([]).forbidden, ["C", "E"]);
    const descendant = analyse(ids, pairs(["BA", "CA", "CD", "AE", "BD"]), "B", "D", [], ["E"]);
    assert.deepEqual(descendant.open, ["B", "A", "C", "D"]);
    assert.deepEqual(descendant.colliders, ["A"]);
    assert.equal(descendant.bad, null);
    const unlinkedChild = analyse(ids, pairs(["BA", "BD"]), "B", "D", [], ["A"]);
    assert.equal(unlinkedChild.ok, true);
    assert.deepEqual(unlinkedChild.minimal, [[]]);
    assert.equal(analyse(ids, [], "B", "D").directed, null);
    assert.equal(analyse(ids, pairs(["DB"]), "B", "D").minimal.length, 0);
    const labels = ["__proto__", "toString", "λᵢ", "x,y", "∅ 🌱"];
    const mapped = study.map(edge => edge.map(v => labels[ids.indexOf(v)]));
    assert.deepEqual(analyse(labels, mapped, labels[1], labels[3]).minimal, [[labels[0]]]);
    assert.deepEqual(loop(mapped, labels[3], labels[1]), [labels[3], labels[1], labels[2], labels[3]]);
    assert.deepEqual(loop([], "a", "a"), ["a", "a"]);
    assert.deepEqual(findCycle(ids, pairs(["AB", "BC", "CB"])), ["B", "C", "B"]);
    assert.deepEqual(findCycle(ids, pairs(["EE"])), ["E", "E"]);
    assert.equal(findCycle(ids, study), null);
    assert.equal(loop(study, "A", "B"), null);
    assert.equal(analyse(ids, [...study, ["A", "B"]], "B", "D", [], ["A"]).ok, true);
    assert.throws(() => analyse(ids, pairs(["BD", "DB"]), "B", "D"), /cycle/);
    assert.throws(() => findCycle(["A", "A"], []), /distinct/);
    assert.throws(() => findCycle(ids, pairs(["AZ"])), /missing/);
    assert.throws(() => findCycle(ids, ["AB"]), /missing/);
    assert.throws(() => analyse(ids, [], "A", "A"), /separate/);
    assert.throws(() => analyse(ids, [], "A", "F"), /diagram/);
    assert.throws(() => trial(["D"]), /adjustment/);
    assert.throws(() => trial(["A"], ["A"]), /adjustment/);
    assert.throws(() => trial([], ["B"]), /measured/);
    console.log("Validation, witnesses and general identifiers passed");
}

function limits() {
    const ids = ["X", "Y"], edges = [["X", "Y"]], sparse = [["X", "Y"]], one = [];
    for (let i = 0; i < 24; ++i) {
        const a = "A" + i, b = "B" + i;
        ids.push(a, b);
        one.push(a);
        edges.push([a, "X"], [a, b], [b, "Y"]);
        sparse.push([a, "X"], [a, "Y"], [b, a]);
    }
    // 2^24 minimal sets. The specifically chosen set is checked independently.
    for (const [label, e] of [["50-node sparse", sparse], ["50-node exponential", edges]]) {
        const durations = [];
        for (let i = 0; i < 8; ++i) {
            const start = performance.now();
            const answer = analyse(ids, e, "X", "Y", [], i % 2 ? one : one.slice(1));
            durations.push(performance.now() - start);
            assert.equal(answer.ok, i % 2 === 1);
            assert.equal(answer.complete, e === sparse);
            assert.ok(answer.minimal.length > 0 && answer.minimal.length <= 256);
            assert.equal(new Set(canonical(answer.minimal)).size, answer.minimal.length);
            for (const set of answer.minimal) {
                assert.equal(set.length, one.length);
                for (let j = 0; j < one.length; ++j)
                    assert.ok(set.includes("A" + j) !== set.includes("B" + j));
            }
        }
        console.log(label, "ms", durations.map(v => v.toFixed(1)).join(", "));
    }
    const blocked = analyse(ids, edges, "X", "Y", ["A0", "B0"]);
    assert.equal(blocked.complete, true);
    assert.deepEqual(blocked.minimal, []);
}

function compare(file) {
    const reference = json(file);
    let acyclic = 0, cyclic = 0, checks = 0;
    for (const c of reference.cases) {
        const { name, nodes, edges, exposure, outcome, unmeasured } = c;
        const cycle = findCycle(nodes, edges);
        assert.equal(cycle === null, c.acyclic, name);
        if (cycle) {
            checkCycle(cycle, edges);
            ++cyclic;
            continue;
        }
        ++acyclic;
        const test = z => analyse(nodes, edges, exposure, outcome, unmeasured, z);
        const result = test([]);
        assert.equal(result.complete, true, name);
        assert.deepEqual(canonical(result.minimal), canonical(c.minimal), name);
        for (const check of c.checks) {
            const choice = test(check.set);
            assert.equal(choice.ok, check.valid, name + " with " + JSON.stringify(check.set));
            if (!choice.ok) assert.ok(choice.bad || choice.open, name + " needs a witness");
            ++checks;
        }
    }
    assert.ok(acyclic && cyclic && checks);
    console.log("DAGitty comparison passed", JSON.stringify({ acyclic, cyclic, checks }));
}

// Independent tiny-graph oracle. Enumerate every simple path, test each
// triple by the collider rule, and compute descendant sets by transitive
// closure. No ancestral restriction, moralisation or separator search.
function exhaustive() {
    const ids = [..."ABCDE"], x = 1, y = 3, bit = [1, 2, 4, 8, 16];
    const sets = [0, 1, 4, 5, 16, 17, 20, 21];
    const choices = ids.flatMap((_, u) => ids.flatMap((_, v) => u < v ? [[[u, v], [v, u]]] : []));
    let dags = 0, questions = 0, arrows = 0, collections = 0;
    const maskIds = mask => ids.filter((_, i) => mask & bit[i]);
    for (let n = 0; n < 3 ** choices.length; ++n) {
        let digit = n;
        const edges = [], out = bit.map(() => 0);
        for (const options of choices) {
            const index = digit % 3;
            digit = Math.floor(digit / 3);
            if (!index) continue;
            const [u, v] = options[index - 1];
            out[u] |= bit[v];
            edges.push([ids[u], ids[v]]);
        }
        const closure = out.slice();
        for (let k = 0; k < 5; ++k)
            for (let v = 0; v < 5; ++v)
                if (closure[v] & bit[k]) closure[v] |= closure[k];
        const hasCycle = closure.some((c, v) => c & bit[v]);
        const cycle = findCycle(ids, edges);
        assert.equal(!!cycle, hasCycle);
        if (hasCycle) {
            checkCycle(cycle, edges);
            continue;
        }
        ++dags;
        for (let u = 0; u < 5; ++u) for (let v = 0; v < 5; ++v) {
            const back = loop(edges, ids[u], ids[v]);
            assert.equal(!!back, u === v || !!(closure[v] & bit[u]));
            if (back) checkCycle(back, [...edges, [ids[u], ids[v]]]);
            ++arrows;
        }
        const directed = [], other = [];
        function walk(p) {
            const v = p.at(-1);
            if (v === y) {
                (p.slice(1).every((w, i) => out[p[i]] & bit[w]) ? directed : other).push(p);
                return;
            }
            for (let w = 0; w < 5; ++w)
                if (!p.includes(w) && ((out[v] & bit[w]) || (out[w] & bit[v]))) walk([...p, w]);
        }
        walk([x]);
        const forbidden = directed.flatMap(p => p.slice(1)).reduce((m, v) => m | bit[v] | closure[v], 0);
        const isOpen = (p, z) => p.slice(1, -1).every((v, i) =>
            (out[p[i]] & bit[v]) && (out[p[i + 2]] & bit[v])
                ? z & (bit[v] | closure[v]) : !(z & bit[v]));
        const valid = sets.filter(z => !(z & forbidden) && !other.some(p => isOpen(p, z)));
        for (const hidden of [0, 1]) {
            const feasible = valid.filter(z => !(z & hidden));
            const minimal = feasible.filter(z => !feasible.some(q => q !== z && (q & z) === q)).map(maskIds);
            for (const z of sets.filter(z => !(z & hidden))) {
                const answer = analyse(ids, edges, "B", "D", maskIds(hidden), maskIds(z));
                const hint = edges.join("/") + " at " + z;
                assert.equal(answer.ok, feasible.includes(z), hint);
                assert.equal(!!answer.directed, !!directed.length, hint);
                assert.equal(!!answer.bad, !!(z & forbidden), hint);
                if (!answer.ok && !answer.bad) assert.ok(answer.open, hint);
                if (answer.open)
                    assert.ok(other.some(p => isOpen(p, z) && p.map(i => ids[i]).join("") === answer.open.join("")), hint);
                if (!z) {
                    assert.ok(answer.complete, hint);
                    assert.deepEqual(canonical(answer.minimal), canonical(minimal), hint);
                    ++collections;
                }
                ++questions;
            }
        }
    }
    assert.equal(dags, 29281);
    console.log("Independent five-node check passed", JSON.stringify({ dags, arrows, questions, collections }));
}

fixtures();
local();
limits();
if (args.includes("--exhaustive")) exhaustive();
if (!args.includes("--local")) compare(args.find(s => !s.startsWith("--")) || path.resolve(__dirname, "fixtures/dagitty-oracle.json"));
