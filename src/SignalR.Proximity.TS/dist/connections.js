/** The object of the contract, for `endPoint.connect`. */
export const monitoringContract = {
    path: "signalr.proximity.iproximitymonitoring",
    signatures: {
        List: [{ key: "Void List()", args: 0 }, { key: "Void List(System.String[])", args: 1 }],
        Listed: "Void Listed(SignalR.Proximity.ProximityConnectionInfo[])",
        Connected: "Void Connected(SignalR.Proximity.ProximityConnectionInfo)",
        Disconnected: "Void Disconnected(SignalR.Proximity.ProximityConnectionInfo, Boolean)",
    },
};
/** The object of the contract, for `endPoint.connect`. */
export const managementContract = {
    path: "signalr.proximity.iproximitymanagement",
    signatures: {
        Disconnect: [{ key: "Void Disconnect()", args: 0 }, { key: "Void Disconnect(System.String[])", args: 1 }],
        DisconnectSession: "Void DisconnectSession(System.String)",
    },
};
