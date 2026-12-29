// Driven by NodeClient.cs: commands arrive on stdin, events leave on stdout, one JSON object per line.
import { createInterface } from "node:readline";
import { ProximityBuilder } from "@signalr-proximity/client";
import type { ITestContract, Step } from "./generated/ITestContract";
import { testContractPath, testContractSignatures } from "./generated/ITestContract";

const emit = (event: string, data: object = {}) => console.log(JSON.stringify({ event, ...data }));
const received = (method: keyof ITestContract) => (...args: unknown[]) => emit("received", { method, args });

const handler: ITestContract = {
    Text: received("Text"),
    TwoTexts: received("TwoTexts"),
    Numbers: received("Numbers"),
    Lists: received("Lists"),
    Move: step => {
        emit("read", { value: `${step.fullName}/${step.state}` });
        received("Move")(step);
    },
    All: received("All"),
    Over: received("Over"),
    Inherited: received("Inherited"),
};

const connection = new ProximityBuilder().withBaseUrl(process.argv[2]).withPath(testContractPath).withUserName("node").build();
connection.attachClient(handler, testContractSignatures);

const notifier = connection.createNotifier<ITestContract>(testContractSignatures);
const step: Step = { fullName: "read", state: "InProgress", note: null, total: 3, day: "2026-12-29" };
const commands: Record<string, (...args: any[]) => unknown> = {
    send: (method: keyof ITestContract, ...args: unknown[]) => (notifier[method] as (...a: unknown[]) => unknown)(...args),
    attach: () => connection.attachClient(handler, testContractSignatures),
    detach: () => connection.detachClient(handler),
    sendStep: () => notifier.Move(step),
};

await connection.start();
emit("ready");

for await (const line of createInterface({ input: process.stdin })) {
    const { id, command, args } = JSON.parse(line);
    try {
        await commands[command](...args);
        emit("done", { id });
    } catch (error) {
        emit("done", { id, error: String(error) });
    }
}
await connection.stop();
process.exit(0);
