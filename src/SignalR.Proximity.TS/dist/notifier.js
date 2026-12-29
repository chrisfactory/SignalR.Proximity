import { keyFor } from "./contract";
export function createNotifier(connection, contract) {
    const to = (Request, Argument = null, Arguments = null) => {
        const methods = Object.entries(contract.signatures).map(([name, signature]) => [name, async (...args) => {
                const request = { Scope: { Request, Argument, Arguments }, Argument: keyFor(name, signature, args.length), Arguments: null };
                await connection.invoke("Interact", request, args);
            }]);
        return Object.fromEntries(methods);
    };
    return {
        toAll: () => to("Notify.All"),
        toAllExcept: (...connectionIds) => to("Notify.All.Except", null, connectionIds),
        toOthers: () => to("Notify.Others"),
        toUsers: (...userIds) => to("Notify.Users", null, userIds),
        toGroups: (...groups) => to("Notify.Groups", null, groups),
        toGroupExcept: (group, ...connectionIds) => to("Notify.Group.Except", group, connectionIds),
        toOthersInGroup: group => to("Notify.Others.In.Group", group),
        toClients: (...connectionIds) => to("Notify.Clients", null, connectionIds),
    };
}
