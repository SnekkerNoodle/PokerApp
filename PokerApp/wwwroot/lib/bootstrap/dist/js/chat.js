let connection;

export async function start(dotNet) {
    connection = new signalR.HubConnectionBuilder()
        .withUrl("/chathub")
        .withAutomaticReconnect()
        .build();

    connection.on("ReceiveMessage", (user, message) =>
        dotNet.invokeMethodAsync("OnMessageReceived", user, message));

    connection.onreconnecting(() =>
        dotNet.invokeMethodAsync("OnConnectionChanged", false));

    connection.onreconnected(() =>
        dotNet.invokeMethodAsync("OnConnectionChanged", true));

    await connection.start();
    await dotNet.invokeMethodAsync("OnConnectionChanged", true);
}

export function send(user, message) {
    if (connection?.state === signalR.HubConnectionState.Connected) {
        return connection.invoke("SendMessage", user, message);
    }
}

export async function stop() {
    if (connection) {
        await connection.stop();
        connection = null;
    }
}