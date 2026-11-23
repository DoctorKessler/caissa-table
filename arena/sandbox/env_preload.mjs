// Loaded with `node --import` beside the kit's env server.
//
// The kit exports state.json and transcript.ndjson from its SIGTERM handler,
// and Windows cannot deliver SIGTERM to another process gracefully. This
// preload watches for a `stop` file in MAKEFUN_STATE_DIR and re-emits the
// event the server already handles. The kit itself is never modified.
import fs from "node:fs";
import path from "node:path";

const dir = process.env.MAKEFUN_STATE_DIR;
if (dir) {
  const stop = path.join(dir, "stop");
  const timer = setInterval(() => {
    if (fs.existsSync(stop)) {
      clearInterval(timer);
      try {
        process.emit("SIGTERM");
      } catch (err) {
        process.stderr.write(`preload: SIGTERM handler failed: ${err}\n`);
        process.exit(1);
      }
    }
  }, 25);
  timer.unref();
}
