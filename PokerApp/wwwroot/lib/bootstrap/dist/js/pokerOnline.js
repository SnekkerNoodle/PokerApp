let connection;
let dotNetReference;
let joinedTableId;

export async function start(dotNet) {
    if (connection) {
        await stop();
    }

    dotNetReference = dotNet;
    joinedTableId = null;
    connection = new signalR.HubConnectionBuilder()
        .withUrl("/pokerhub")
        .withAutomaticReconnect()
        .build();

    connection.on("OpenRoomsUpdated", rooms =>
        dotNet.invokeMethodAsync("OnOpenRoomsUpdated", rooms));

    connection.on("TableUpdated", snapshot =>
        dotNet.invokeMethodAsync("OnTableUpdated", snapshot));

    connection.on("TableLeft", () => {
        joinedTableId = null;
        return dotNet.invokeMethodAsync("OnTableLeft");
    });

    connection.on("PrivateHandDealt", hand =>
        dotNet.invokeMethodAsync("OnPrivateHandDealt", hand));

    connection.on("GameUpdated", snapshot =>
        dotNet.invokeMethodAsync("OnGameUpdated", snapshot));

    connection.on("HostStatusChanged", isHost =>
        dotNet.invokeMethodAsync("OnHostStatusChanged", isHost));

    connection.on("PrivateHandValueUpdated", handValue =>
        dotNet.invokeMethodAsync("OnPrivateHandValueUpdated", handValue));

    connection.on("ScoresSaved", () =>
        dotNet.invokeMethodAsync("OnScoresSaved"));

    connection.on("ScoreSaveFailed", message =>
        dotNet.invokeMethodAsync("OnScoreSaveFailed", message));

    connection.onreconnecting(() =>
        dotNet.invokeMethodAsync("OnConnectionChanged", false));

    connection.onreconnected(async () => {
        if (joinedTableId) {
            try {
                await connection.invoke("JoinTable", joinedTableId);
            } catch (error) {
                joinedTableId = null;
                await dotNet.invokeMethodAsync("OnTableLeft");
                await dotNet.invokeMethodAsync(
                    "OnConnectionError",
                    error?.message || "Nem sikerült visszacsatlakozni a szobához.");
            }
        }
        await refreshOpenRooms();
        await dotNet.invokeMethodAsync("OnConnectionChanged", true);
    });

    connection.onclose(() => {
        joinedTableId = null;
        return dotNet.invokeMethodAsync("OnConnectionChanged", false);
    });

    await connection.start();
    await refreshOpenRooms();
    await dotNet.invokeMethodAsync("OnConnectionChanged", true);
}

async function refreshOpenRooms() {
    if (connection?.state === signalR.HubConnectionState.Connected) {
        const rooms = await connection.invoke("GetOpenRooms");
        await dotNetReference.invokeMethodAsync("OnOpenRoomsUpdated", rooms);
    }
}

export async function joinTable(tableId) {
    if (connection?.state !== signalR.HubConnectionState.Connected) {
        throw new Error("Nincs aktív kapcsolat.");
    }
    await connection.invoke("JoinTable", tableId);
    joinedTableId = tableId;
}

export async function leaveTable() {
    if (connection?.state !== signalR.HubConnectionState.Connected) {
        throw new Error("Nincs aktív kapcsolat.");
    }
    await connection.invoke("LeaveTable");
    joinedTableId = null;
}

export async function stop() {
    if (connection) {
        const currentConnection = connection;
        connection = null;
        joinedTableId = null;
        await currentConnection.stop();
    }
}

export function submitAction(action) {
    if (connection?.state !== signalR.HubConnectionState.Connected) {
        throw new Error("Nincs aktív kapcsolat.");
    }
    return connection.invoke("SubmitAction", action);
}

export function startGame() {
    if (connection?.state !== signalR.HubConnectionState.Connected) {
        throw new Error("Nincs aktív kapcsolat.");
    }
    return connection.invoke("StartGame");
}

export function continueGame() {
    if (connection?.state !== signalR.HubConnectionState.Connected) {
        throw new Error("Nincs aktív kapcsolat.");
    }
    return connection.invoke("ContinueGame");
}