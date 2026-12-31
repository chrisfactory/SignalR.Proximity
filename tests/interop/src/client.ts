// Driven by NodeClient.cs: commands arrive on stdin, events leave on stdout, one JSON object per line.
import { createInterface } from "node:readline";
import { managementContract, monitoringContract, ProximityEndPoint } from "@signalr-proximity/client";
import { testContract, type ITestContract, type Step } from "./generated/ITestContract";

const emit = (event: string, data: object = {}) => console.log(JSON.stringify({ event, ...data }));
const received = (method: keyof ITestContract) => (...args: unknown[]) => emit("received", { method, args });

const handler: ITestContract = {
    Text: (...args) => {
        received("Text")(...args);
        if (args[0] === "careless") throw new Error("careless receiver");
    },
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
const delays: number[] | null = keepConnected ? null : JSON.parse(process.argv[3] || "null");
if (delays) endPoint.withAutomaticReconnect(delays);
let tokens = 0;
if (process.argv[8]) endPoint.configureConnection(o => o.accessTokenFactory = () => ++tokens > Number(process.argv[8]) ? `t${tokens}` : JSON.parse("<html>"));
const logger = process.argv[4];
if (logger === "function") endPoint.withLogger(error => emit("logged", { message: error.message }));
if (logger === "logger") endPoint.withLogger({ log: (level, message) => emit("logged", { level, message }) });
const connection = endPoint.connect(testContract, process.argv[5] || undefined);
if (process.argv[6]) connection.hubConnection.serverTimeoutInMilliseconds = Number(process.argv[6]);
connection.client.attach(handler);
connection.onStateChanged(state => emit("state", { state }));
const endRefusals = connection.onRefused(refusal => emit("refused", { statusCode: refusal.statusCode }));
connection.onConnected(() => { throw new Error("careless subscriber"); });
connection.onConnected(async () => { throw new Error("careless later"); });
connection.onConnected(() => emit("connected", { state: connection.state }));
connection.onConnected(() => emit("unwanted"))();

const notifier = connection.notifier.toAll();
const step: Step = { fullName: "read", state: "InProgress", note: null, total: 3, day: "2026-12-29" };
const monitoring = endPoint.connect(monitoringContract);
monitoring.client.attach({
    List: () => { },
    Listed: connections => emit("listed", { connections }),
    Connected: connection => emit("arrived", { connection }),
    Disconnected: (connection, requested) => emit("left", { connection, requested }),
});
const management = endPoint.connect(managementContract);
// Nobody awaits these.
const forget = (text: string) => { notifier.Text(text); };
const commands: Record<string, (...args: any[]) => unknown> = {
    send: (method: keyof ITestContract, ...args: unknown[]) => (notifier[method] as (...a: unknown[]) => unknown)(...args),
    sendTo: (target: "toAll", targets: string[], method: keyof ITestContract, ...args: unknown[]) =>
        ((connection.notifier[target] as (...t: string[]) => typeof notifier)(...targets)[method] as (...a: unknown[]) => unknown)(...args),
    latest: (delay: number, key: string | null, user: string, method: "Text" | "TwoTexts", ...args: string[]) =>
        (connection.notifier.atMostEvery(delay, key ?? undefined).toUsers(user)[method] as (...a: string[]) => void)(...args),
    // A progress, a little at a time.
    progress: async (delay: number, count: number, label: string) => {
        const all = connection.notifier.atMostEvery(delay).toAll();
        for (let i = 1; i <= count; i++) {
            all.Text(`${label}${i}`);
            if (i % 10 === 0) await new Promise(resolve => setTimeout(resolve, 10));
        }
    },
    latestThenChange: () => {
        const changing = { ...step };
        const all = connection.notifier.atMostEvery(3_600_000).toAll();
        all.Move(step);
        all.Move(changing);
        changing.fullName = "changed";
    },
    latestOf: (delay: number) => { connection.notifier.atMostEvery(delay); },
    // Together, and the join in the middle.
    sendThenJoin: (group: string) => Promise.all([notifier.Text("1"), notifier.Text("2"), connection.client.joinGroups(group), notifier.Text("3")]),
    keepConnectedFor: (delay: number) => { new ProximityEndPoint("http://localhost").keepConnected(delay); },
    urlOf: (path: string) => new ProximityEndPoint("http://localhost/base").withUserName("a b").connect(testContract, path).hubConnection.baseUrl,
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
    ignoreRefusals: endRefusals,
    addCarelessCallbacks: () => {
        connection.onRefused(() => { throw new Error("careless"); });
        connection.onRefused(async () => { throw new Error("careless later"); });
    },
    monitor: () => monitoring.start(),
    list: (user: string) => monitoring.notifier.toUsers(user).List(),
    disconnect: async (user: string, contracts?: string[]) => {
        await management.start();
        const target = management.notifier.toUsers(user);
        await (contracts ? target.Disconnect(contracts) : target.Disconnect());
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
    stopWithoutWaiting: () => { connection.stop(); },
    state: () => connection.state,
    attachIncomplete: () => connection.client.attach({} as ITestContract),
    sendStep: () => notifier.Move(step),
};

const waits = !!process.argv[7];
const starting = waits ? Promise.resolve() : connection.start();
starting.catch(() => { }); // observed by the command "started"
if (!keepConnected && !delays) await starting;
emit("ready");

for await (const line of createInterface({ input: process.stdin })) {
    const { id, command, args } = JSON.parse(line);
    // Without waiting: a page can stop while it is starting.
    (async () => commands[command](...args))().then(result => emit("done", { id, result }), error => emit("done", { id, error: String(error) }));
}
await monitoring.stop();
await management.stop();
await connection.stop();
process.exit(0);
