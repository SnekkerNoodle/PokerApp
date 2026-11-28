let connection;

export async function start(dotNet) {
    connection = new signalR.HubConnectionBuilder()
        .withUrl("/pokerhub")
        .withAutomaticReconnect()
        .build();

    connection.onreconnecting(() =>
        dotNet.invokeMethodAsync("OnConnectionChanged", false));

    connection.onreconnected(() =>
        dotNet.invokeMethodAsync("OnConnectionChanged", true));

    await connection.start();
    await dotNet.invokeMethodAsync("OnConnectionChanged", true);
}

export async function stop() {
    if (connection) {
        await connection.stop();
        connection = null;
    }
}