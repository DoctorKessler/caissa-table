// Run the bundled make.fun house search locally without starting its HTTP env.
// The bundle stays in kit/; this worker writes a temporary export-only copy.
import { readFileSync, mkdtempSync, writeFileSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { pathToFileURL } from "node:url";
import { createInterface } from "node:readline";

const [bundlePath, opponent] = process.argv.slice(2);
const limits = {
  "depth-2": { depth: 2, nodes: 0 },
  "depth-3": { depth: 3, nodes: 0 },
  "depth-4": { depth: 4, nodes: 0 },
  "nodes-100k": { depth: 64, nodes: 100_000 },
  "nodes-250k": { depth: 64, nodes: 250_000 },
  "nodes-500k": { depth: 64, nodes: 500_000 },
  "nodes-1M": { depth: 64, nodes: 1_000_000 },
  "nodes-2M": { depth: 64, nodes: 2_000_000 },
};

async function main() {
  if (!bundlePath || !limits[opponent]) throw new Error(`unsupported house opponent: ${opponent}`);
  const source = readFileSync(bundlePath, "utf8");
  const startup = source.lastIndexOf("\ntry {\n  start();");
  if (startup < 0) throw new Error("kit server bundle has no recognized startup block");

  const tempDir = mkdtempSync(join(tmpdir(), "makefun-house-"));
  const modulePath = join(tempDir, "house.mjs");
  writeFileSync(
    modulePath,
    `${source.slice(0, startup)}\nexport { Game, fastAlphabetaMove, moveUci };\n`,
    "utf8",
  );
  process.on("exit", () => {
    try { rmSync(tempDir, { recursive: true, force: true }); } catch {}
  });

  const { Game, fastAlphabetaMove, moveUci } = await import(pathToFileURL(modulePath).href);
  process.stdout.write(`${JSON.stringify({ ready: true })}\n`);
  const input = createInterface({ input: process.stdin, crlfDelay: Infinity });
  for await (const line of input) {
    try {
      const request = JSON.parse(line);
      const game = new Game();
      for (const move of request.moves || []) {
        if (!game.play(move)) throw new Error(`illegal history move ${move}`);
      }
      const stats = {};
      const move = fastAlphabetaMove(game.position, limits[opponent], game.hashes, stats);
      process.stdout.write(`${JSON.stringify({ uci: moveUci(move), nodes: stats.nodes, score_cp: stats.score })}\n`);
    } catch (error) {
      process.stdout.write(`${JSON.stringify({ error: String(error?.message || error) })}\n`);
    }
  }
}

main().catch((error) => {
  process.stderr.write(`${error?.stack || error}\n`);
  process.exitCode = 1;
});
