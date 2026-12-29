// The package as npm publishes it, installed in an empty folder and used without any build tool.
import { execSync } from "node:child_process";
import { mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";

const directory = mkdtempSync(join(tmpdir(), "proximity-package-"));
const run = (command, cwd = directory) => execSync(command, { cwd, encoding: "utf8", stdio: ["ignore", "pipe", "inherit"] }).trim();
const write = (name, text) => writeFileSync(join(directory, name), text);
const use = `const page = new ProximityEndPoint("http://localhost").connect({ path: "chat", signatures: {} });
if (page.state !== "Disconnected") throw new Error(page.state);
`;

try {
    const [{ filename }] = JSON.parse(run(`npm pack --json --pack-destination "${directory}"`, resolve("../../src/SignalR.Proximity.TS")));
    write("package.json", JSON.stringify({ private: true }));
    // SignalR is the one of these tests: nothing is downloaded.
    run(`npm install --offline --no-audit --no-fund "./${filename}" "${resolve("node_modules/@microsoft/signalr")}"`);

    write("module.mjs", `import { ProximityEndPoint } from "@signalr-proximity/client";\n${use}`);
    run("node module.mjs");

    write("typed.mts", `import { ProximityEndPoint, type ConnectionState } from "@signalr-proximity/client";
export const state: ConnectionState = new ProximityEndPoint("http://localhost").connect({ path: "chat", signatures: {} }).state;
// @ts-expect-error the type is known, not any
export const wrong: number = state;
`);
    run(`node "${resolve("node_modules/typescript/bin/tsc")}" --noEmit --strict --module nodenext --target es2022 --lib es2022,dom --skipLibCheck typed.mts`);
    console.log(`${filename}: loaded and typed in Node`);
} finally {
    rmSync(directory, { recursive: true, force: true });
}
