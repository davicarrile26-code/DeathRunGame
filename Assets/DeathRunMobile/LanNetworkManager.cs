using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.SceneManagement;

[Serializable]
public class LanRoomInfo
{
    public string roomName;
    public string hostNickname;
    public string ipAddress;
    public int port;

    public string DisplayName
    {
        get { return roomName + "  |  " + hostNickname + "  |  " + ipAddress; }
    }
}

[Serializable]
internal class LanPacket
{
    public string type;
    public string nickname;
    public string room;
    public string scene;
    public string reason;
    public float x;
    public float y;
    public float z;
    public float rx;
    public float ry;
    public float rz;
    public int port;
    public int maxPlayers;
}

public sealed class LanNetworkManager : MonoBehaviour
{
    private const int TcpPort = 26791;
    private const int DiscoveryPort = 26792;
    private const int MaxPlayers = 12;
    private const float StateSendInterval = 0.1f;

    private readonly ConcurrentDictionary<string, Peer> _peers =
        new ConcurrentDictionary<string, Peer>();
    private readonly ConcurrentDictionary<string, LanRoomInfo> _rooms =
        new ConcurrentDictionary<string, LanRoomInfo>();
    private readonly ConcurrentDictionary<string, LanPacket> _remoteStates =
        new ConcurrentDictionary<string, LanPacket>();
    private readonly ConcurrentQueue<string> _pendingScenes =
        new ConcurrentQueue<string>();
    private readonly Dictionary<string, RemoteAvatar> _avatars =
        new Dictionary<string, RemoteAvatar>();
    private readonly object _peerLock = new object();
    private readonly object _clientWriteLock = new object();

    private TcpListener _listener;
    private TcpClient _client;
    private StreamWriter _clientWriter;
    private Thread _acceptThread;
    private Thread _clientThread;
    private Thread _beaconThread;
    private Thread _discoveryThread;
    private UdpClient _discoverySocket;

    private volatile bool _running;
    private volatile bool _discovering;
    private volatile bool _isHosting;
    private volatile bool _isConnected;
    private volatile string _statusMessage = "Desconectado";

    private string _nickname;
    private string _roomName;
    private string _activeSceneName = "MainMenu";
    private GameObject _localPlayer;
    private float _nextStateSend;

    public bool IsHosting { get { return _isHosting; } }
    public bool IsConnected { get { return _isConnected; } }
    public bool IsOnline { get { return _isHosting || _isConnected; } }
    public string Status { get { return _statusMessage; } }
    public string LocalAddress { get { return GetLocalIPv4(); } }

    private sealed class Peer
    {
        public string Id;
        public string Nickname;
        public TcpClient Client;
        public StreamWriter Writer;
        public readonly object WriteLock = new object();
    }

    private sealed class RemoteAvatar
    {
        public GameObject Root;
        public Transform NameLabel;
        public Vector3 PositionOffset;
    }

    private void Awake()
    {
        _activeSceneName = SceneManager.GetActiveScene().name;
    }

    private void Update()
    {
        string sceneName;
        while (_pendingScenes.TryDequeue(out sceneName))
        {
            if (!string.IsNullOrEmpty(sceneName) &&
                Application.CanStreamedLevelBeLoaded(sceneName) &&
                SceneManager.GetActiveScene().name != sceneName)
            {
                SceneManager.LoadScene(sceneName);
            }
        }

        if (IsOnline && Time.time >= _nextStateSend)
        {
            _nextStateSend = Time.time + StateSendInterval;
            SendLocalPlayerState();
        }

        if (!IsOnline && _avatars.Count > 0)
        {
            _remoteStates.Clear();
            ClearAvatars();
        }

        UpdateRemoteAvatars();
    }

    public void StartHost(string roomName, string nickname)
    {
        Stop();
        _nickname = CleanNickname(nickname);
        _roomName = string.IsNullOrWhiteSpace(roomName)
            ? _nickname + "'s Room"
            : roomName.Trim();

        if (_nickname.Length < 3)
        {
            _statusMessage = "Entre com um nickname valido antes de criar a sala.";
            return;
        }

        if (_roomName.Length > 24)
            _roomName = _roomName.Substring(0, 24);

        try
        {
            _activeSceneName = SceneManager.GetActiveScene().name;
            _listener = new TcpListener(IPAddress.Any, TcpPort);
            _listener.Start();

            _running = true;
            _isHosting = true;
            SceneManager.sceneLoaded += OnSceneLoaded;

            _acceptThread = new Thread(AcceptLoop);
            _acceptThread.IsBackground = true;
            _acceptThread.Start();

            _beaconThread = new Thread(BeaconLoop);
            _beaconThread.IsBackground = true;
            _beaconThread.Start();

            _statusMessage = "Sala criada. IP local: " + LocalAddress +
                             "  |  Porta: " + TcpPort;
        }
        catch (Exception exception)
        {
            Stop();
            _statusMessage = "Nao foi possivel criar a sala: " + exception.Message;
        }
    }

    public void StartDiscovery()
    {
        StopDiscovery();
        _rooms.Clear();
        _discovering = true;
        _statusMessage = "Procurando salas na mesma rede Wi-Fi...";

        _discoveryThread = new Thread(DiscoveryLoop);
        _discoveryThread.IsBackground = true;
        _discoveryThread.Start();
    }

    public List<LanRoomInfo> GetDiscoveredRooms()
    {
        return _rooms.Values
            .OrderBy(room => room.roomName)
            .ToList();
    }

    public void Join(string ipAddress, string nickname)
    {
        Stop();
        StopDiscovery();

        _nickname = CleanNickname(nickname);
        if (_nickname.Length < 3)
        {
            _statusMessage = "Nickname invalido.";
            return;
        }

        if (string.IsNullOrWhiteSpace(ipAddress))
        {
            _statusMessage = "Digite o IP local do host.";
            return;
        }

        _running = true;
        SceneManager.sceneLoaded += OnSceneLoaded;
        _statusMessage = "Conectando a " + ipAddress.Trim() + "...";

        string targetAddress = ipAddress.Trim();
        _clientThread = new Thread(() => ClientLoop(targetAddress));
        _clientThread.IsBackground = true;
        _clientThread.Start();
    }

    public void Disconnect()
    {
        Stop();
    }

    private void Stop()
    {
        _running = false;
        _isHosting = false;
        _isConnected = false;
        _discovering = false;

        SceneManager.sceneLoaded -= OnSceneLoaded;
        StopDiscovery();

        try { if (_listener != null) _listener.Stop(); } catch { }
        _listener = null;

        try { if (_client != null) _client.Close(); } catch { }
        _client = null;
        _clientWriter = null;

        foreach (Peer peer in _peers.Values)
        {
            try { peer.Client.Close(); } catch { }
        }

        _peers.Clear();
        _remoteStates.Clear();
        ClearAvatars();
        _statusMessage = "Desconectado";
    }

    private void StopDiscovery()
    {
        _discovering = false;
        try
        {
            if (_discoverySocket != null)
                _discoverySocket.Close();
        }
        catch { }
        _discoverySocket = null;
    }

    private void AcceptLoop()
    {
        while (_running && _isHosting)
        {
            TcpClient incoming = null;
            try
            {
                incoming = _listener.AcceptTcpClient();
                incoming.NoDelay = true;
                TcpClient captured = incoming;
                Thread worker = new Thread(() => HandlePeer(captured));
                worker.IsBackground = true;
                worker.Start();
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                if (!_running)
                    break;
            }
            catch (Exception)
            {
                if (incoming != null)
                {
                    try { incoming.Close(); } catch { }
                }
            }
        }
    }

    private void HandlePeer(TcpClient client)
    {
        Peer peer = null;
        try
        {
            NetworkStream stream = client.GetStream();
            StreamReader reader = new StreamReader(stream, Encoding.UTF8);
            StreamWriter writer = new StreamWriter(stream, Encoding.UTF8);
            writer.AutoFlush = true;

            string helloLine = reader.ReadLine();
            LanPacket hello = Deserialize(helloLine);
            if (hello == null || hello.type != "hello")
            {
                writer.WriteLine(Serialize(new LanPacket {
                    type = "reject",
                    reason = "Handshake invalido."
                }));
                return;
            }

            string requestedNickname = CleanNickname(hello.nickname);
            if (requestedNickname.Length < 3 || requestedNickname.Length > 16)
            {
                writer.WriteLine(Serialize(new LanPacket {
                    type = "reject",
                    reason = "Nickname invalido."
                }));
                return;
            }

            lock (_peerLock)
            {
                bool duplicate = string.Equals(requestedNickname, _nickname,
                    StringComparison.OrdinalIgnoreCase) ||
                    _peers.Values.Any(existing => string.Equals(
                        existing.Nickname, requestedNickname,
                        StringComparison.OrdinalIgnoreCase));

                if (duplicate || _peers.Count >= MaxPlayers - 1)
                {
                    writer.WriteLine(Serialize(new LanPacket {
                        type = "reject",
                        reason = duplicate
                            ? "Esse nickname ja esta na sala."
                            : "A sala esta cheia."
                    }));
                    return;
                }

                peer = new Peer {
                    Id = Guid.NewGuid().ToString("N"),
                    Nickname = requestedNickname,
                    Client = client,
                    Writer = writer
                };
                _peers[peer.Id] = peer;
            }

            writer.WriteLine(Serialize(new LanPacket {
                type = "welcome",
                room = _roomName,
                nickname = _nickname,
                scene = _activeSceneName,
                maxPlayers = MaxPlayers
            }));

            foreach (LanPacket state in _remoteStates.Values)
                WritePeer(peer, state);

            string line;
            while (_running && client.Connected && (line = reader.ReadLine()) != null)
            {
                LanPacket packet = Deserialize(line);
                if (packet == null)
                    continue;

                if (packet.type == "state")
                {
                    packet.nickname = peer.Nickname;
                    _remoteStates[peer.Nickname] = packet;
                    BroadcastToPeers(packet, peer.Id);
                }
            }
        }
        catch (IOException) { }
        catch (SocketException) { }
        catch (ObjectDisposedException) { }
        catch (Exception) { }
        finally
        {
            if (peer != null)
            {
                Peer removed;
                _peers.TryRemove(peer.Id, out removed);
                _remoteStates.TryRemove(peer.Nickname, out _);
                BroadcastToPeers(new LanPacket {
                    type = "leave",
                    nickname = peer.Nickname
                }, peer.Id);
                _statusMessage = "Jogador saiu: " + peer.Nickname;
            }

            try { client.Close(); } catch { }
        }
    }

    private void ClientLoop(string ipAddress)
    {
        TcpClient client = null;
        try
        {
            client = new TcpClient();
            client.NoDelay = true;
            client.Connect(ipAddress, TcpPort);

            NetworkStream stream = client.GetStream();
            StreamReader reader = new StreamReader(stream, Encoding.UTF8);
            StreamWriter writer = new StreamWriter(stream, Encoding.UTF8);
            writer.AutoFlush = true;

            _client = client;
            _clientWriter = writer;

            writer.WriteLine(Serialize(new LanPacket {
                type = "hello",
                nickname = _nickname
            }));

            string response = reader.ReadLine();
            LanPacket welcome = Deserialize(response);
            if (welcome == null || welcome.type != "welcome")
            {
                string reason = welcome != null ? welcome.reason : "Resposta invalida do host.";
                _statusMessage = "Nao foi possivel entrar: " + reason;
                _running = false;
                return;
            }

            _isConnected = true;
            _statusMessage = "Conectado a sala: " + welcome.room;
            if (!string.IsNullOrEmpty(welcome.scene))
                _pendingScenes.Enqueue(welcome.scene);

            string line;
            while (_running && _isConnected && (line = reader.ReadLine()) != null)
                HandleClientPacket(Deserialize(line));
        }
        catch (Exception exception)
        {
            if (_running)
                _statusMessage = "Falha na conexao: " + exception.Message;
        }
        finally
        {
            _isConnected = false;
            _running = false;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            try { if (client != null) client.Close(); } catch { }
            _client = null;
            _clientWriter = null;
        }
    }

    private void HandleClientPacket(LanPacket packet)
    {
        if (packet == null)
            return;

        if (packet.type == "state" && !string.IsNullOrEmpty(packet.nickname))
        {
            _remoteStates[packet.nickname] = packet;
        }
        else if (packet.type == "leave" && !string.IsNullOrEmpty(packet.nickname))
        {
            LanPacket ignored;
            _remoteStates.TryRemove(packet.nickname, out ignored);
        }
        else if (packet.type == "scene" && !string.IsNullOrEmpty(packet.scene))
        {
            _pendingScenes.Enqueue(packet.scene);
        }
    }

    private void BroadcastToPeers(LanPacket packet, string excludedPeerId = null)
    {
        string json = Serialize(packet);
        foreach (Peer peer in _peers.Values)
        {
            if (peer.Id == excludedPeerId)
                continue;

            try
            {
                lock (peer.WriteLock)
                    peer.Writer.WriteLine(json);
            }
            catch { }
        }
    }

    private void WritePeer(Peer peer, LanPacket packet)
    {
        try
        {
            lock (peer.WriteLock)
                peer.Writer.WriteLine(Serialize(packet));
        }
        catch { }
    }

    private void SendClientPacket(LanPacket packet)
    {
        try
        {
            StreamWriter writer = _clientWriter;
            if (writer == null)
                return;

            lock (_clientWriteLock)
                writer.WriteLine(Serialize(packet));
        }
        catch
        {
            _isConnected = false;
        }
    }

    private void SendLocalPlayerState()
    {
        if (_localPlayer == null || !_localPlayer.activeInHierarchy)
            _localPlayer = FindLocalPlayer();

        if (_localPlayer == null)
            return;

        Vector3 position = _localPlayer.transform.position;
        Vector3 rotation = _localPlayer.transform.eulerAngles;

        LanPacket packet = new LanPacket {
            type = "state",
            nickname = _nickname,
            x = position.x,
            y = position.y,
            z = position.z,
            rx = rotation.x,
            ry = rotation.y,
            rz = rotation.z
        };

        _remoteStates[_nickname] = packet;

        if (_isHosting)
            BroadcastToPeers(packet);
        else if (_isConnected)
            SendClientPacket(packet);
    }

    private void UpdateRemoteAvatars()
    {
        HashSet<string> seen = new HashSet<string>();

        foreach (KeyValuePair<string, LanPacket> pair in _remoteStates)
        {
            LanPacket state = pair.Value;
            if (state == null || string.IsNullOrEmpty(state.nickname) ||
                string.Equals(state.nickname, _nickname, StringComparison.OrdinalIgnoreCase))
                continue;

            seen.Add(state.nickname);
            RemoteAvatar avatar;
            if (!_avatars.TryGetValue(state.nickname, out avatar))
            {
                avatar = CreateRemoteAvatar(state.nickname);
                _avatars[state.nickname] = avatar;
            }

            if (avatar.Root != null)
            {
                Vector3 targetPosition = new Vector3(state.x, state.y, state.z) +
                                         avatar.PositionOffset;
                Quaternion targetRotation = Quaternion.Euler(state.rx, state.ry, state.rz);
                avatar.Root.transform.position = Vector3.Lerp(
                    avatar.Root.transform.position, targetPosition, Time.deltaTime * 14f);
                avatar.Root.transform.rotation = Quaternion.Slerp(
                    avatar.Root.transform.rotation, targetRotation, Time.deltaTime * 14f);
            }

            Camera mainCamera = Camera.main;
            if (avatar.NameLabel != null && mainCamera != null)
                avatar.NameLabel.rotation = Quaternion.LookRotation(
                    avatar.NameLabel.position - mainCamera.transform.position);
        }

        List<string> toRemove = new List<string>();
        foreach (string nickname in _avatars.Keys)
        {
            if (!seen.Contains(nickname))
                toRemove.Add(nickname);
        }

        foreach (string nickname in toRemove)
        {
            RemoteAvatar avatar = _avatars[nickname];
            if (avatar.Root != null)
                Destroy(avatar.Root);
            _avatars.Remove(nickname);
        }
    }

    private RemoteAvatar CreateRemoteAvatar(string nickname)
    {
        GameObject root = null;
        Vector3 positionOffset = Vector3.zero;
        GameObject player = FindLocalPlayer();

        if (player != null)
        {
            root = Instantiate(player);
            root.name = "RemotePlayer_" + nickname;
            root.tag = "Untagged";

            Behaviour[] behaviours = root.GetComponentsInChildren<Behaviour>(true);
            foreach (Behaviour behaviour in behaviours)
            {
                if (!(behaviour is Animator))
                    behaviour.enabled = false;
            }

            Collider[] colliders = root.GetComponentsInChildren<Collider>(true);
            foreach (Collider collider in colliders)
                collider.enabled = false;

            AudioSource[] audioSources = root.GetComponentsInChildren<AudioSource>(true);
            foreach (AudioSource audioSource in audioSources)
                audioSource.Stop();
        }
        else
        {
            root = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            root.name = "RemotePlayer_" + nickname;
            root.transform.localScale = new Vector3(0.7f, 1f, 0.7f);
            positionOffset = Vector3.up;
            Collider collider = root.GetComponent<Collider>();
            if (collider != null)
                collider.enabled = false;
        }

        GameObject labelObject = new GameObject("Nickname");
        labelObject.transform.SetParent(root.transform, false);
        labelObject.transform.localPosition = Vector3.up * 2.2f;

        TextMesh label = labelObject.AddComponent<TextMesh>();
        label.text = nickname;
        label.anchor = TextAnchor.LowerCenter;
        label.alignment = TextAlignment.Center;
        label.characterSize = 0.08f;
        label.fontSize = 48;
        label.color = Color.white;

        return new RemoteAvatar {
            Root = root,
            NameLabel = labelObject.transform,
            PositionOffset = positionOffset
        };
    }

    private GameObject FindLocalPlayer()
    {
        GameObject player = null;
        try { player = GameObject.FindGameObjectWithTag("Player"); }
        catch { }

        if (player != null)
            return player;

        CharacterController controller = FindObjectOfType<CharacterController>();
        return controller != null ? controller.gameObject : null;
    }

    private void ClearAvatars()
    {
        foreach (RemoteAvatar avatar in _avatars.Values)
        {
            if (avatar.Root != null)
                Destroy(avatar.Root);
        }

        _avatars.Clear();
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        _activeSceneName = scene.name;
        _localPlayer = null;
        _remoteStates.Clear();
        ClearAvatars();

        if (_isHosting)
        {
            BroadcastToPeers(new LanPacket {
                type = "scene",
                scene = scene.name
            });
        }
    }

    private void BeaconLoop()
    {
        try
        {
            using (UdpClient udp = new UdpClient())
            {
                udp.EnableBroadcast = true;

                while (_running && _isHosting)
                {
                    LanPacket beacon = new LanPacket {
                        type = "beacon",
                        nickname = _nickname,
                        room = _roomName,
                        port = TcpPort,
                        maxPlayers = MaxPlayers
                    };

                    byte[] bytes = Encoding.UTF8.GetBytes(Serialize(beacon));
                    udp.Send(bytes, bytes.Length,
                        new IPEndPoint(IPAddress.Broadcast, DiscoveryPort));
                    Thread.Sleep(1000);
                }
            }
        }
        catch (Exception exception)
        {
            if (_running)
                _statusMessage = "Sala criada, mas a descoberta automatica falhou: " + exception.Message;
        }
    }

    private void DiscoveryLoop()
    {
        try
        {
            using (UdpClient udp = new UdpClient())
            {
                udp.Client.SetSocketOption(
                    SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
                udp.Client.ReceiveTimeout = 1000;
                _discoverySocket = udp;

                while (_discovering)
                {
                    try
                    {
                        IPEndPoint endpoint = new IPEndPoint(IPAddress.Any, 0);
                        byte[] bytes = udp.Receive(ref endpoint);
                        string json = Encoding.UTF8.GetString(bytes);
                        LanPacket beacon = Deserialize(json);

                        if (beacon == null || beacon.type != "beacon" ||
                            string.IsNullOrEmpty(beacon.nickname) ||
                            string.Equals(beacon.nickname, _nickname, StringComparison.OrdinalIgnoreCase))
                            continue;

                        LanRoomInfo room = new LanRoomInfo {
                            roomName = beacon.room,
                            hostNickname = beacon.nickname,
                            ipAddress = endpoint.Address.ToString(),
                            port = beacon.port > 0 ? beacon.port : TcpPort
                        };

                        _rooms[room.ipAddress] = room;
                    }
                    catch (SocketException exception)
                    {
                        if (exception.SocketErrorCode != SocketError.TimedOut &&
                            exception.SocketErrorCode != SocketError.WouldBlock)
                            break;
                    }
                }
            }
        }
        catch (Exception exception)
        {
            if (_discovering)
                _statusMessage = "Falha ao procurar salas: " + exception.Message;
        }
        finally
        {
            _discoverySocket = null;
        }
    }

    private string GetLocalIPv4()
    {
        try
        {
            IPAddress[] addresses = Dns.GetHostEntry(Dns.GetHostName()).AddressList;
            foreach (IPAddress address in addresses)
            {
                if (address.AddressFamily == AddressFamily.InterNetwork &&
                    !IPAddress.IsLoopback(address) &&
                    !address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                    return address.ToString();
            }
        }
        catch { }

        return "IP nao encontrado";
    }

    private static string CleanNickname(string nickname)
    {
        string clean = (nickname ?? string.Empty).Trim();
        clean = clean.Replace("\r", string.Empty).Replace("\n", string.Empty);
        return clean;
    }

    private static string Serialize(LanPacket packet)
    {
        return JsonUtility.ToJson(packet);
    }

    private static LanPacket Deserialize(string json)
    {
        if (string.IsNullOrEmpty(json))
            return null;

        try { return JsonUtility.FromJson<LanPacket>(json); }
        catch { return null; }
    }

    private void OnDestroy()
    {
        Stop();
    }

    private void OnApplicationQuit()
    {
        Stop();
    }
}
