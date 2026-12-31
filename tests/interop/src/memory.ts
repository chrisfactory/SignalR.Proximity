// Run by MemoryTests.cs with --expose-gc: writes the bytes that each round of a scenario leaves behind.
import { HubConnectionBuilder, LogLevel } from "@microsoft/signalr";
import { ProximityEndPoint } from "@signalr-proximity/client";
import { testContract, type ITestContract } from "./generated/ITestContract";

const [url, count] = [process.argv[2], Number(process.argv[3])];
const pause = (delay: number) => new Promise(resolve => setTimeout(resolve, delay));
const handler = () => new Proxy({}, { get: () => () => { } }) as ITestContract;

async function used(): Promise<number> {
    for (let i = 0; i < 3; i++) {
        await pause(30);
        globalThis.gc!();
    }
    return process.memoryUsage().heapUsed;
}

// A leak grows in every window, a cache that fills only in some: hence the smallest one.
async function growth(name: string, rounds: number, round: () => unknown): Promise<void> {
    const run = async () => {
        for (let i = 0; i < rounds; i++) await round();
        return used();
    };
    await run();
    let before = await run();
    let smallest = Infinity;
    for (let window = 0; window < 4; window++) {
        const after = await run();
        smallest = Math.min(smallest, (after - before) / rounds);
        before = after;
    }
    console.log(`=${name} ${smallest.toFixed(0)}`);
}

const leak: string[][] = [];
await growth("leak", count, () => leak.push(Array.from({ length: 250 }, (_, i) => `${i}`)));

await growth("alone", count, async () => {
    const alone = new HubConnectionBuilder().withUrl(`${url}/${testContract.path}`).configureLogging(LogLevel.None).build();
    await alone.start();
    await alone.stop();
});

const endPoint = new ProximityEndPoint(url).withUserName("page");
await growth("connections", count, async () => {
    const connection = endPoint.connect(testContract);
    connection.client.attach(handler());
    connection.onConnected(() => { });
    await connection.start();
    await connection.client.joinGroups("group");
    await connection.notifier.toAll().Text("x");
    await connection.stop();
});

const connection = endPoint.connect(testContract);
await connection.start();
await growth("subscriptions", count * 5, async () => {
    const receiver = handler();
    connection.client.attach(receiver);
    const ends = [connection.onConnected(() => { }), connection.onStateChanged(() => { }), connection.onRefused(() => { })];
    const group = `${Math.random()}`;
    await connection.client.joinGroups(group);
    await connection.notifier.toGroups(group).Text(group);
    await connection.client.quitGroups(group);
    ends.forEach(end => end());
    connection.client.detach(receiver);
});
await connection.stop();
process.exit(0);
