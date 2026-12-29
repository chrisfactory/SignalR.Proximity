/** The object of the contract, for `endPoint.connect`. */
export const connectionsContract = {
    path: "signalr.proximity.iproximityconnections",
    signatures: {
        Disconnect: [{ key: "Void Disconnect()", args: 0 }, { key: "Void Disconnect(System.String[])", args: 1 }],
        List: [{ key: "Void List()", args: 0 }, { key: "Void List(System.String[])", args: 1 }],
        Listed: "Void Listed(SignalR.Proximity.ProximityConnectionInfo[])",
        Disconnected: "Void Disconnected(SignalR.Proximity.ProximityConnectionInfo[])",
    },
};
