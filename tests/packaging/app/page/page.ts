import { ProximityEndPoint } from "@signalr-proximity/client";
import { chat, type Origin } from "./IChat.js";

const url = process.argv[2];
const connection = new ProximityEndPoint(url).withUserName("page").connect(chat);
const heard = new Set<Origin>();
connection.client.attach({ Say: message => { if (message.fullText) heard.add(message.origin); } });
await connection.start();
await fetch(`${url}/greet?username=page`);

// The program may not be there yet: said until it answers, and a little longer for it.
const end = Date.now() + 60_000;
for (let extra = 0; extra < 5; extra += heard.has("Program") ? 1 : 0) {
    if (Date.now() > end) throw new Error("Nothing came from the program.");
    await connection.notifier.toOthers().Say({ fullText: "I am a page", origin: "Page" });
    await new Promise(resolve => setTimeout(resolve, 200));
}
if (!heard.has("Server")) throw new Error("Nothing came from the server.");
if (heard.has("Page")) throw new Error("toOthers came back.");
await connection.stop();
process.exit(0);
