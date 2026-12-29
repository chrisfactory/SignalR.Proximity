// Driven by NodeClient.cs: commands arrive on stdin, events leave on stdout, one JSON object per line.
import { createInterface } from "node:readline";
import { connectionsContract, ProximityEndPoint, type ProximityConnection, type ProximityConnections } from "@signalr-proximity/client";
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

const endPoint = new ProximityEndPoint(process.argv[2]).withUserName("node");
const keepConnected = process.argv[3] === "keepConnected";
if (keepConnected) endPoint.keepConnected(100);
const logger = process.argv[4];
if (logger === "function") endPoint.withLogger(error => emit("logged", { message: error.message }));
if (logger === "logger") endPoint.withLogger({ log: (level, message) => emit("logged", { level, message }) });
const connection = endPoint.connect(testContract, process.argv[5] || undefined);
connection.client.attach(handler);
connection.onStateChanged(state => emit("state", { state }));
connection.onConnected(() => { throw new Error("careless subscriber"); });
connection.onConnected(async () => { throw new Error("careless later"); });
connection.onConnected(() => emit("connected", { state: connection.state }));
connection.onConnected(() => emit("unwanted"))();

const notifier = connection.notifier.toAll();
const step: Step = { fullName: "read", state: "InProgress", note: null, total: 3, day: "2026-12-29" };
let connections: ProximityConnection<ProximityConnections> | undefined;
const connectConnections = async () => {
    const opened = endPoint.connect(connectionsContract);
    opened.client.attach({
        Disconnect: () => { },
        List: () => { },
        Listed: connections => emit("listed", { connections }),
        Disconnected: connections => emit("disconnected", { connections }),
    });
    await opened.start();
    return opened;
};
// Nobody awaits these.
const forget = (text: string) => { notifier.Text(text); };
const commands: Record<string, (...args: any[]) => unknown> = {
    send: (method: keyof ITestContract, ...args: unknown[]) => (notifier[method] as (...a: unknown[]) => unknown)(...args),
    attach: () => connection.client.attach(handler),
    detach: () => connection.client.detach(handler),
    forget,
    burst: (count: number) => {
        for (let i = 0; i < count; i++) forget(`${i}`);
        return connection.stop();
    },
    sendThenChange: () => {
        const changing = { ...step };
        notifier.Move(changing);
        changing.fullName = "changed";
    },
    forgetGroups: () => { connection.client.joinGroups("a"); },
    join: (...groups: string[]) => connection.client.joinGroups(...groups),
    quit: (...groups: string[]) => connection.client.quitGroups(...groups),
    disconnect: async (user: string, contracts?: string[]) => {
        connections ??= await connectConnections();
        const target = connections.notifier.toUsers(user);
        await (contracts ? target.Disconnect(contracts) : target.Disconnect());
    },
    list: async (user: string) => {
        connections ??= await connectConnections();
        await connections.notifier.toUsers(user).List();
    },
    start: () => connection.start(),
    connectionId: () => connection.connectionId,
    // An application that wants its connection back, whatever ended it.
    restartWhenDisconnected: () => {
        const end = connection.onStateChanged(state => {
            if (state !== "Disconnected") return;
            end();
            connection.start().catch(error => emit("restartFailed", { error: String(error) }));
        });
    },
    stopThenStart: () => { connection.stop(); return connection.start(); },
    startThenStop: () => { connection.start().catch(() => { }); return connection.stop(); },
    started: () => starting,
    stop: () => connection.stop(),
    state: () => connection.state,
    attachIncomplete: () => connection.client.attach({} as ITestContract),
    sendStep: () => notifier.Move(step),
};

const starting = connection.start();
starting.catch(() => { }); // observed by the command "started"
if (!keepConnected) await starting;
emit("ready");

for await (const line of createInterface({ input: process.stdin })) {
    const { id, command, args } = JSON.parse(line);
    try {
        emit("done", { id, result: await commands[command](...args) });
    } catch (error) {
        emit("done", { id, error: String(error) });
    }
}
await connections?.stop();
await connection.stop();
process.exit(0);
