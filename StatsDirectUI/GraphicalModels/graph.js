// Causal DAGs, one exposure and one outcome, total effect.
// IDs are opaque. Grouping, captions and workbook positions have no role here.
(function () {
    "use strict";

    function adjacency(ids) {
        return new Map(ids.map(id => [id, new Set()]));
    }

    function graph(ids, edges) {
        const children = adjacency(ids), parents = adjacency(ids);
        if (children.size !== ids.length || ids.some(id => typeof id !== "string" || !id.length))
            throw new Error("Each variable needs a distinct identifier.");
        for (const edge of edges) {
            if (!Array.isArray(edge) || edge.length !== 2 || edge.some(id => !children.has(id)))
                throw new Error("An arrow refers to a missing variable.");
            children.get(edge[0]).add(edge[1]);
            parents.get(edge[1]).add(edge[0]);
        }
        return { children, parents };
    }

    // All searches include their starting vertices. With a destination, return
    // one shortest path; otherwise return the whole reachable component.
    function search(adj, starts, target, blocked) {
        const queue = [...new Set(starts)];
        const via = new Map(queue.map(v => [v, null]));
        for (let i = 0; i < queue.length; ++i) {
            const v = queue[i];
            if (v === target) {
                const path = [];
                for (let at = v; at !== null; at = via.get(at)) path.push(at);
                return path.reverse();
            }
            for (const w of adj.get(v)) {
                if (via.has(w) || blocked?.has(w)) continue;
                via.set(w, v);
                queue.push(w);
            }
        }
        return target === undefined ? new Set(queue) : null;
    }

    function loop(edges, from, to) {
        const ids = Array.from(new Set([from, to, ...edges.flat()]));
        const back = search(graph(ids, edges).children, [to], from);
        return back ? [from, ...back] : null;
    }

    function cycle(children) {
        const done = new Set(), active = new Map(), stack = [];
        function enter(id) {
            active.set(id, stack.length);
            stack.push({ id, next: children.get(id).values() });
        }
        for (const start of children.keys()) {
            if (done.has(start)) continue;
            enter(start);
            while (stack.length) {
                const frame = stack[stack.length - 1], step = frame.next.next();
                if (step.done) {
                    done.add(frame.id);
                    active.delete(frame.id);
                    stack.pop();
                } else if (active.has(step.value)) {
                    return [...stack.slice(active.get(step.value)).map(f => f.id), step.value];
                } else if (!done.has(step.value)) enter(step.value);
            }
        }
        return null;
    }

    function findCycle(ids, edges) {
        return cycle(graph(ids, edges).children);
    }

    // Moralise the ancestral subgraph. Each family (the child and all of its
    // parents) becomes a clique, including families with unmeasured members.
    function moral(parents, targets) {
        const ancestors = [...search(parents, targets)];
        const adj = adjacency(ancestors);
        for (const v of ancestors) {
            const family = [v, ...parents.get(v)];
            for (let i = 1; i < family.length; ++i) {
                for (let j = 0; j < i; ++j) {
                    adj.get(family[i]).add(family[j]);
                    adj.get(family[j]).add(family[i]);
                }
            }
        }
        return adj;
    }

    // Recover an actual trail with arrow directions from the directed graph.
    // A shortcut between married parents in a moral graph is not an arrow.
    function witness(children, parents, x, y, adjust) {
        const activated = search(parents, adjust);
        const queue = [], seenHead = new Set(), seenTail = new Set();
        function visit(id, head, prev) {
            const seen = head ? seenHead : seenTail;
            if (seen.has(id)) return;
            seen.add(id);
            queue.push({ id, head, prev });
        }
        visit(x, false, null);
        for (let i = 0; i < queue.length; ++i) {
            const step = queue[i], v = step.id;
            if (v === y) {
                const path = [];
                for (let at = step; at; at = at.prev) path.push(at.id);
                return path.reverse();
            }
            // Arriving on an arrowhead then leaving via a parent creates a
            // collider. It contributes only if it or a descendant is selected.
            if (step.head ? activated.has(v) : !adjust.has(v))
                for (const p of parents.get(v)) visit(p, false, step);
            if (!adjust.has(v))
                for (const c of children.get(v)) visit(c, true, step);
        }
        return null;
    }

    // Minimal sets come from minimal vertex separators in the fixed moral
    // graph of ancestors of the endpoints. No non-ancestor is needed in one.
    function enumerate(ids, adj, x, y, eligible) {
        const route = cut => search(adj, [x], y, cut);
        const available = new Set(ids.filter(id => adj.has(id) && eligible(id)));
        if (route(available)) return { minimal: [], complete: true };
        if (!route(new Set())) return { minimal: [[]], complete: true };

        const size = [...adj.values()].reduce((n, neighbours) => n + neighbours.size, adj.size);
        const limit = Math.max(1, Math.min(4096, Math.floor(2000000 / size)));
        const pending = [{ cut: new Set(), skip: new Set() }];
        const minimal = [];
        let visited = 0;
        while (pending.length && visited++ < limit && minimal.length < 256) {
            const { cut, skip } = pending.pop();
            const path = route(cut);
            if (path) {
                // A separator must meet this path. In each later branch,
                // exclude earlier choices so a set is never returned twice.
                for (const v of path) {
                    if (!available.has(v) || skip.has(v)) continue;
                    pending.push({ cut: new Set([...cut, v]), skip: new Set(skip) });
                    skip.add(v);
                }
            } else {
                // Each member of a minimal cut must touch both components.
                const left = search(adj, [x], undefined, cut);
                const right = search(adj, [y], undefined, cut);
                const touches = (v, side) => {
                    for (const w of adj.get(v)) if (side.has(w)) return true;
                    return false;
                };
                if ([...cut].every(v => touches(v, left) && touches(v, right)))
                    minimal.push(ids.filter(id => cut.has(id)));
            }
        }
        if (!minimal.length) {
            // Search budget reached. Starting with a known separator, strip
            // dispensable members to give the investigator one valid answer.
            const cut = new Set(available);
            for (const v of available) {
                cut.delete(v);
                if (route(cut)) cut.add(v);
            }
            minimal.push(ids.filter(id => cut.has(id)));
        }
        const order = new Map(ids.map((v, i) => [v, i]));
        minimal.sort((a, b) => {
            if (a.length !== b.length) return a.length - b.length;
            for (let i = 0; i < a.length; ++i)
                if (a[i] !== b[i]) return order.get(a[i]) - order.get(b[i]);
            return 0;
        });
        return { minimal, complete: pending.length === 0 };
    }

    function analyse(ids, edges, x, y, unmeasured = [], adjust = []) {
        const g = graph(ids, edges), hidden = new Set(unmeasured), z = new Set(adjust);
        if (cycle(g.children)) throw new Error("Remove the directed cycle before checking adjustment.");
        if ([x, y, ...hidden, ...z].some(v => !g.children.has(v)))
            throw new Error("Choose variables that are on the diagram.");
        if (x === y || hidden.has(x) || hidden.has(y))
            throw new Error("Choose separate measured variables for exposure and outcome.");
        if (z.has(x) || z.has(y) || adjust.some(v => hidden.has(v)))
            throw new Error("Only measured variables other than the exposure and outcome can be used for adjustment.");

        // Remove only the first edge of each causal path from exposure to
        // outcome. The removed edges' targets and their descendants are
        // forbidden for the total effect, including the outcome's descendants.
        const causes = search(g.parents, [y]);
        const first = [...g.children.get(x)].filter(v => causes.has(v));
        const forbidden = search(g.children, first);
        const back = graph(ids, edges.filter(([a, b]) => a !== x || !causes.has(b)));
        const candidates = v => v !== x && v !== y && !hidden.has(v) && !forbidden.has(v);
        const sets = enumerate(ids, moral(back.parents, [x, y]), x, y, candidates);

        // A non-minimal chosen set may include non-ancestors and may have
        // opened new paths. Include its ancestors in a fresh graph.
        const bad = adjust.find(v => forbidden.has(v)) ?? null;
        const connected = search(moral(back.parents, [x, y, ...z]), [x], y, z) !== null;
        const open = connected ? witness(back.children, back.parents, x, y, z) : null;
        const colliders = open ? open.filter((v, i) => i > 0 && i < open.length - 1 &&
            back.parents.get(v).has(open[i - 1]) && back.parents.get(v).has(open[i + 1])) : [];
        const directed = bad !== null && causes.has(bad)
            ? [...search(g.children, [x], bad), ...search(g.children, [bad], y).slice(1)]
            : search(g.children, [x], y);
        return { ...sets, ok: bad === null && !connected, bad, open, directed, colliders,
            forbidden: ids.filter(v => v !== y && forbidden.has(v)) };
    }

    const api = Object.freeze({ loop, findCycle, analyse });
    if (typeof module !== "undefined" && module.exports) module.exports = api;
    if (typeof window !== "undefined") window.SDGraph = api;
})();
