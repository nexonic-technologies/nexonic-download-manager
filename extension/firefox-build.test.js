// The Firefox add-on runs its background as one classic script joined by scripts/build-extensions.py. This loads that
// script with stand-in browser APIs, so a function left out of the join (a ReferenceError at start-up) fails here.
import { test } from "node:test";
import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { fileURLToPath } from "node:url";
import path from "node:path";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");

test("the joined Firefox background script starts and defines every imported function", () => {
  const code = execFileSync("python3", ["-c",
    "import importlib.util,sys;s=importlib.util.spec_from_file_location('b','scripts/build-extensions.py');m=importlib.util.module_from_spec(s);s.loader.exec_module(m);sys.stdout.write(m.firefox_background())",
  ], { cwd: root, encoding: "utf8" });
  const any = new Proxy(function () { return Promise.resolve([]); }, {
    get: (t, p) => (p === "then" ? undefined : any),
    apply: () => Promise.resolve([]),
  });
  const sandbox = { chrome: any, navigator: { userAgent: "test", languages: ["en"] }, fetch: async () => ({ ok: false, json: async () => [], text: async () => "" }) };
  const names = ["applyAdblock", "isDangerous", "noteDangerous", "adblockSite", "cleanFileName", "send"];
  const check = new Function(...Object.keys(sandbox), `${code}\nreturn [${names.map((n) => `typeof ${n}`).join(", ")}];`);
  assert.deepEqual(check(...Object.values(sandbox)), names.map(() => "function"));
});
