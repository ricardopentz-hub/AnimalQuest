using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

public class MultiplayerClient : MonoBehaviour
{
    private const string PlayerIdKey = "AnimalQuest.PlayerId";
    private const string AccessTokenKey = "AnimalQuest.AccessToken";
    private const string DisplayNameKey = "AnimalQuest.DisplayName";
    private const string IdentityServerKey = "AnimalQuest.IdentityServer";
    private const float NetworkSendInterval = 0.1f;

    [Serializable]
    private sealed class GuestRequest
    {
        public string displayName;
    }

    [Serializable]
    private sealed class GuestResponse
    {
        public string playerId;
        public string accessToken;
        public string displayName;
    }

    [Serializable]
    private sealed class ClientMessage
    {
        public string type;
        public string playerId;
        public string accessToken;
        public string room;
        public int currentLevel;
        public double x;
        public double z;
    }

    [Serializable]
    private sealed class PlayerState
    {
        public string playerId;
        public string displayName;
        public double x;
        public double z;
    }

    [Serializable]
    private sealed class ProfileState
    {
        public string playerId;
        public string displayName;
        public int currentLevel;
        public string[] collection;
    }

    [Serializable]
    private sealed class ServerMessage
    {
        public string type;
        public string room;
        public string message;
        public int currentLevel;
        public ProfileState profile;
        public PlayerState[] players;
    }

    [Serializable]
    private sealed class ProgressRequest
    {
        public string playerId;
        public string accessToken;
        public int currentLevel;
        public string[] collection;
    }

    private readonly ConcurrentQueue<string> incomingMessages = new ConcurrentQueue<string>();
    private readonly Dictionary<string, GameObject> remotePlayers = new Dictionary<string, GameObject>();
    private readonly SemaphoreSlim sendLock = new SemaphoreSlim(1, 1);
    private AnimalQuestGame game;
    private string serverUrl = "http://localhost:5000";
    private string roomCode = "meadow";
    private string displayName = "Explorer";
    private string playerId;
    private string accessToken;
    private string status = "Offline";
    private bool connecting;
    private float sendTimer;
    private ClientWebSocket socket;
    private CancellationTokenSource cancellation;

    public bool IsConnected
    {
        get { return socket != null && socket.State == WebSocketState.Open; }
    }

    public void Initialize(AnimalQuestGame gameManager)
    {
        game = gameManager;
        playerId = PlayerPrefs.GetString(PlayerIdKey, "");
        accessToken = PlayerPrefs.GetString(AccessTokenKey, "");
        displayName = PlayerPrefs.GetString(DisplayNameKey, "Explorer");
    }

    private void Update()
    {
        while (incomingMessages.TryDequeue(out string json))
        {
            HandleMessage(json);
        }
    }

    public void SendMovement(Vector3 direction, float speed, float deltaTime)
    {
        if (!IsConnected || direction.sqrMagnitude == 0f)
        {
            return;
        }

        sendTimer += deltaTime;
        if (sendTimer < NetworkSendInterval)
        {
            return;
        }

        Vector3 desiredPosition = transform.position + direction.normalized * speed * sendTimer;
        sendTimer = 0f;
        SendJson(new ClientMessage
        {
            type = "move",
            x = desiredPosition.x,
            z = desiredPosition.z
        });
    }

    public void SaveProgress(int currentLevel, List<string> collection)
    {
        if (string.IsNullOrEmpty(playerId) || string.IsNullOrEmpty(accessToken))
        {
            return;
        }

        StartCoroutine(SaveProgressRoutine(currentLevel, collection.ToArray()));
    }

    private void OnGUI()
    {
        bool touchControls = Input.touchSupported;
        int fontSize = touchControls ? 20 : 16;
        GUI.skin.box.fontSize = fontSize;
        GUI.skin.label.fontSize = fontSize;
        GUI.skin.button.fontSize = fontSize;
        GUI.skin.textField.fontSize = fontSize;
        Rect safeArea = Screen.safeArea;
        float panelWidth = Mathf.Min(360f, safeArea.width * 0.46f);
        float panelHeight = IsConnected ? 140f : 246f;
        float topMargin = touchControls ? Screen.height - safeArea.yMax + 16f : 16f;
        GUILayout.BeginArea(new Rect(safeArea.xMax - panelWidth - 16f, topMargin, panelWidth, panelHeight), GUI.skin.box);
        GUILayout.Label("MULTIPLAYER  •  " + status);
        if (IsConnected)
        {
            GUILayout.Label("Room: " + roomCode + "  •  " + remotePlayers.Count + " other player(s)");
            if (GUILayout.Button("Disconnect", GUILayout.Height(30f)))
            {
                Disconnect();
            }
        }
        else
        {
            serverUrl = GUILayout.TextField(serverUrl);
            roomCode = GUILayout.TextField(roomCode);
            displayName = GUILayout.TextField(displayName);
            GUI.enabled = !connecting;
            if (GUILayout.Button(connecting ? "Connecting..." : "Join online room", GUILayout.Height(34f)))
            {
                StartCoroutine(ConnectRoutine());
            }
            GUI.enabled = true;
        }
        GUILayout.EndArea();
    }

    private IEnumerator ConnectRoutine()
    {
        connecting = true;
        status = "Connecting...";
        if (string.IsNullOrWhiteSpace(serverUrl) || string.IsNullOrWhiteSpace(roomCode))
        {
            status = "Enter a server URL and room code.";
            connecting = false;
            yield break;
        }

        if (roomCode.Length < 3 || roomCode.Length > 24)
        {
            status = "Room code must be 3-24 characters.";
            connecting = false;
            yield break;
        }

        if (!Uri.TryCreate(serverUrl, UriKind.Absolute, out Uri serverUri) ||
            (serverUri.Scheme != Uri.UriSchemeHttp && serverUri.Scheme != Uri.UriSchemeHttps))
        {
            status = "Server URL must start with http:// or https://.";
            connecting = false;
            yield break;
        }

        string normalizedServer = serverUrl.TrimEnd('/');
        if (!string.Equals(PlayerPrefs.GetString(IdentityServerKey, ""), normalizedServer, StringComparison.OrdinalIgnoreCase))
        {
            playerId = "";
            accessToken = "";
        }

        if (string.IsNullOrEmpty(playerId) || string.IsNullOrEmpty(accessToken))
        {
            GuestRequest guestRequest = new GuestRequest { displayName = displayName };
            UnityWebRequest request = CreateJsonPostRequest("/api/guests", guestRequest);
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                status = "Guest sign-in failed: " + request.error;
                request.Dispose();
                connecting = false;
                yield break;
            }

            GuestResponse guest = JsonUtility.FromJson<GuestResponse>(request.downloadHandler.text);
            request.Dispose();
            if (guest == null || string.IsNullOrEmpty(guest.playerId) || string.IsNullOrEmpty(guest.accessToken))
            {
                status = "Server returned an invalid guest account.";
                connecting = false;
                yield break;
            }

            playerId = guest.playerId;
            accessToken = guest.accessToken;
            displayName = guest.displayName;
            PlayerPrefs.SetString(PlayerIdKey, playerId);
            PlayerPrefs.SetString(AccessTokenKey, accessToken);
            PlayerPrefs.SetString(IdentityServerKey, normalizedServer);
            PlayerPrefs.SetString(DisplayNameKey, displayName);
            PlayerPrefs.Save();
        }

        Uri websocketUri;
        try
        {
            string address = serverUrl.TrimEnd('/');
            if (address.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                address = "wss://" + address.Substring("https://".Length);
            }
            else if (address.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                address = "ws://" + address.Substring("http://".Length);
            }
            websocketUri = new Uri(address + "/ws");
        }
        catch (UriFormatException)
        {
            status = "Server URL is invalid.";
            connecting = false;
            yield break;
        }

        cancellation = new CancellationTokenSource();
        socket = new ClientWebSocket();
        Task connectTask = socket.ConnectAsync(websocketUri, cancellation.Token);
        while (!connectTask.IsCompleted)
        {
            yield return null;
        }

        if (connectTask.IsFaulted || connectTask.IsCanceled)
        {
            status = connectTask.Exception == null ? "Connection cancelled." : connectTask.Exception.GetBaseException().Message;
            Disconnect(true);
            yield break;
        }

        Task sendTask = SendJsonAsync(new ClientMessage
        {
            type = "join",
            playerId = playerId,
            accessToken = accessToken,
            room = roomCode,
            currentLevel = game.CurrentLevel
        }, cancellation.Token);
        while (!sendTask.IsCompleted)
        {
            yield return null;
        }

        if (sendTask.IsFaulted)
        {
            status = "Could not join the room.";
            Disconnect();
            yield break;
        }

        connecting = false;
        status = "Waiting for room...";
        _ = ReceiveLoop(socket, cancellation.Token);
    }

    private IEnumerator SaveProgressRoutine(int currentLevel, string[] animals)
    {
        ProgressRequest progress = new ProgressRequest
        {
            playerId = playerId,
            accessToken = accessToken,
            currentLevel = currentLevel,
            collection = animals
        };
        UnityWebRequest request = CreateJsonPostRequest("/api/progress", progress);
        yield return request.SendWebRequest();
        if (request.result != UnityWebRequest.Result.Success)
        {
            QueueError("Cloud save failed: " + request.error);
        }
        request.Dispose();
    }

    private UnityWebRequest CreateJsonPostRequest(string path, object payload)
    {
        UnityWebRequest request = new UnityWebRequest(serverUrl.TrimEnd('/') + path, UnityWebRequest.kHttpVerbPOST);
        request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(payload)));
        request.downloadHandler = new DownloadHandlerBuffer();
        request.SetRequestHeader("Content-Type", "application/json");
        return request;
    }

    private async Task ReceiveLoop(ClientWebSocket client, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[4096];
        try
        {
            while (client.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
            {
                using (System.IO.MemoryStream payload = new System.IO.MemoryStream())
                {
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await client.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            incomingMessages.Enqueue(JsonUtility.ToJson(new ServerMessage { type = "disconnected" }));
                            return;
                        }
                        if (result.MessageType != WebSocketMessageType.Text || payload.Length + result.Count > 8192)
                        {
                            QueueError("Invalid server message.");
                            return;
                        }
                        payload.Write(buffer, 0, result.Count);
                    }
                    while (!result.EndOfMessage);

                    incomingMessages.Enqueue(Encoding.UTF8.GetString(payload.ToArray()));
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            QueueError("Connection lost: " + exception.Message);
        }
    }

    private void HandleMessage(string json)
    {
        ServerMessage message = JsonUtility.FromJson<ServerMessage>(json);
        if (message == null)
        {
            status = "Received an invalid server response.";
            return;
        }

        if (message.type == "welcome")
        {
            status = "Online";
            if (message.profile != null)
            {
                game.MergeCloudProgress(message.currentLevel, message.profile.collection);
            }
            ApplyPlayers(message.players);
        }
        else if (message.type == "state")
        {
            ApplyPlayers(message.players);
        }
        else if (message.type == "error")
        {
            status = message.message;
            if (message.message != null && message.message.StartsWith("Connection lost:", StringComparison.Ordinal))
            {
                Disconnect(true);
            }
        }
        else if (message.type == "disconnected")
        {
            Disconnect();
        }
    }

    private void ApplyPlayers(PlayerState[] players)
    {
        if (players == null)
        {
            return;
        }

        HashSet<string> activeIds = new HashSet<string>();
        foreach (PlayerState playerState in players)
        {
            if (playerState == null || string.IsNullOrEmpty(playerState.playerId))
            {
                continue;
            }

            activeIds.Add(playerState.playerId);
            if (playerState.playerId == playerId)
            {
                transform.position = new Vector3((float)playerState.x, 0.95f, (float)playerState.z);
                continue;
            }

            if (!remotePlayers.TryGetValue(playerState.playerId, out GameObject remote))
            {
                remote = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                remote.name = "Online explorer - " + playerState.displayName;
                int hueIndex = (playerState.playerId.GetHashCode() & 0x7fffffff) % 360;
                remote.GetComponent<Renderer>().material.color = Color.HSVToRGB(hueIndex / 360f, 0.7f, 0.9f);
                remotePlayers.Add(playerState.playerId, remote);
            }
            remote.transform.position = new Vector3((float)playerState.x, 0.95f, (float)playerState.z);
        }

        List<string> departed = new List<string>();
        foreach (KeyValuePair<string, GameObject> remote in remotePlayers)
        {
            if (!activeIds.Contains(remote.Key))
            {
                Destroy(remote.Value);
                departed.Add(remote.Key);
            }
        }
        foreach (string playerKey in departed)
        {
            remotePlayers.Remove(playerKey);
        }
    }

    private void SendJson(ClientMessage message)
    {
        if (socket != null && cancellation != null)
        {
            _ = SafeSendJsonAsync(message, cancellation.Token);
        }
    }

    private async Task SafeSendJsonAsync(ClientMessage message, CancellationToken cancellationToken)
    {
        try
        {
            await SendJsonAsync(message, cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            QueueError("Could not send game state: " + exception.Message);
        }
    }

    private async Task SendJsonAsync(ClientMessage message, CancellationToken cancellationToken)
    {
        await sendLock.WaitAsync(cancellationToken);
        try
        {
            if (socket == null || socket.State != WebSocketState.Open)
            {
                return;
            }

            byte[] payload = Encoding.UTF8.GetBytes(JsonUtility.ToJson(message));
            await socket.SendAsync(new ArraySegment<byte>(payload), WebSocketMessageType.Text, true, cancellationToken);
        }
        finally
        {
            sendLock.Release();
        }
    }

    private void QueueError(string message)
    {
        incomingMessages.Enqueue(JsonUtility.ToJson(new ServerMessage { type = "error", message = message }));
    }

    private void Disconnect(bool preserveStatus = false)
    {
        string previousStatus = status;
        connecting = false;
        if (cancellation != null)
        {
            cancellation.Cancel();
            cancellation.Dispose();
            cancellation = null;
        }
        if (socket != null)
        {
            socket.Abort();
            socket.Dispose();
            socket = null;
        }
        foreach (GameObject remote in remotePlayers.Values)
        {
            Destroy(remote);
        }
        remotePlayers.Clear();
        status = preserveStatus ? previousStatus : "Offline";
    }

    private void OnDestroy()
    {
        Disconnect();
        sendLock.Dispose();
    }
}
