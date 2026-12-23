"use strict";
// Shared by the engine tests of Propensity Scores and Regression: where the page's engine, the recipe behind Continue in R
// and the teaching data are, and how R is run.
//
// R is found from STATSDIRECT_RSCRIPT (GitHub's workflow sets it), else the newest R under C:\Program Files\R, else the
// Rscript on the path.  It is run with --vanilla: no profile, no site or user library, nothing saved.
const path = require("node:path"), fs = require("node:fs");
const { spawnSync } = require("node:child_process");

const root = path.resolve(__dirname, "../../StatsDirectUI/Propensity");
const csv = path.join(__dirname, "fixtures/lalonde.csv");

function rscript() {
    if (process.env.STATSDIRECT_RSCRIPT) return process.env.STATSDIRECT_RSCRIPT;
    const base = "C:/Program Files/R";
    const installed = fs.existsSync(base)
        ? fs.readdirSync(base).filter(name => /^R-\d/.test(name))
            .sort((a, b) => b.localeCompare(a, undefined, { numeric: true }))
            .map(name => path.join(base, name, "bin", "Rscript.exe")).find(file => fs.existsSync(file))
        : null;
    return installed || "Rscript";
}

// Runs one R script and returns what it printed. Anything on the error stream fails the test: the scripts print warnings as
// errors or not at all.
function runR(args) {
    const program = rscript();
    const run = spawnSync(program, ["--vanilla", ...args],
        { encoding: "utf8", maxBuffer: 64e6, windowsHide: true, env: { ...process.env, LC_ALL: "C" } });
    if (run.error) throw new Error("R could not be started (" + program + "): " + run.error.message + ". Set STATSDIRECT_RSCRIPT to Rscript.exe.");
    if (run.status !== 0 || run.stderr.trim()) throw new Error("R failed in " + path.basename(args[0]) + ": " + (run.stderr || run.stdout).slice(-3000));
    return run.stdout;
}

// The LaLonde teaching data as MatchIt distributes them (614 people, 185 of them in the training programme): the same rows,
// in the same order, as columns CJ to CS of the Regression sheet of the Example workbook.
const records = fs.readFileSync(csv, "utf8").trim().split(/\r?\n/).slice(1).map(row => row.split(","));
if (records.length !== 614) throw new Error("fixtures/lalonde.csv should hold 614 people");

module.exports = {
    root, csv, records, rscript, runR,
    recipe: path.join(root, "analysis.R"),
    engine: () => require(path.join(root, "engine.js")),
};
