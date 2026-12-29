// Driven by NodeClient.cs: commands arrive on stdin, events leave on stdout, one JSON object per line.
import { createInterface } from "node:readline";
import { ProximityEndPoint } from "@signalr-proximity/client";
import { testContract, type ITestContract, type Step } from "./generated/ITestContract";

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

const connection = new ProximityEndPoint(process.argv[2]).withUserName("node").connect(testContract);
connection.client.attach(handler);

const notifier = connection.notifier.toAll();
const step: Step = { fullName: "read", state: "InProgress", note: null, total: 3, day: "2026-12-29" };
const commands: Record<string, (...args: any[]) => unknown> = {
    send: (method: keyof ITestContract, ...args: unknown[]) => (notifier[method] as (...a: unknown[]) => unknown)(...args),
    attach: () => connection.client.attach(handler),
    detach: () => connection.client.detach(handler),
    attachIncomplete: () => connection.client.attach({} as ITestContract),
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
