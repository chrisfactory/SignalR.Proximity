// Never run: "npm run typecheck" fails when a line below an expected error compiles.
import { ProximityEndPoint, type ProximityContract } from "@signalr-proximity/client";
import { legacyContract } from "./generated/ILegacyContract";
import { testContract, type ITestContract } from "./generated/ITestContract";

interface IOrders { Changed(order: string): void }
interface IStock { Changed(product: string, left: number): void }
declare const orders: ProximityContract<IOrders>;
declare const stock: ProximityContract<IStock>;

export async function mistakes(endPoint: ProximityEndPoint, handler: ITestContract) {
    const connection = endPoint.connect(orders);
    connection.client.attach({ Changed: order => order.toUpperCase() });
    await connection.notifier.toAll().Changed("1");

    // @ts-expect-error A handler of another contract.
    connection.client.attach({ Changed: (product: string, left: number) => { product + left; } });
    // @ts-expect-error A method is missing.
    connection.client.attach({});
    // @ts-expect-error The arguments of another contract.
    await connection.notifier.toAll().Changed("1", 2);
    // @ts-expect-error No such target.
    connection.notifier.toUser("a");
    // @ts-expect-error One contract for another, although both have a method of this name.
    const mixed: ProximityContract<IOrders> = stock;
    // @ts-expect-error The other way round, where every handler would fit.
    const reversed: ProximityContract<IStock> = orders;
    // @ts-expect-error Two generated contracts.
    const generated: ProximityContract<ITestContract> = legacyContract;

    const overloads = endPoint.connect(testContract);
    overloads.client.attach(handler);
    // Every overload returns a promise.
    await overloads.notifier.toAll().Over("a").then(() => overloads.notifier.toGroups("g").Over("a", 1)).catch(() => { });
    // @ts-expect-error No overload takes this.
    await overloads.notifier.toAll().Over(1);
    return [mixed, reversed, generated];
}
