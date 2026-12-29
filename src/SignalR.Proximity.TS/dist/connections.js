/** The object of the contract, for `endPoint.connect`. */
export const connectionsContract = {
    path: "signalr.proximity.iproximityconnections",
    signatures: {
        Disconnect: [{ key: "Void Disconnect()", args: 0 }, { key: "Void Disconnect(System.String[])", args: 1 }],
        Disconnected: "Void Disconnected(System.String[], Int32)",
    },
};
