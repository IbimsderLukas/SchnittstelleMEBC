using UnityEngine;
using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

/// <summary>
/// SensorManager — Webcam + GPS Integration für Unity.
/// 
/// Webcam:  Direkt über WebCamTexture (nativ in Unity).
/// GPS:     Empfängt Daten per UDP von einem externen Python-Script
///          das den seriellen GPS-Sensor ausliest.
///          (Vermeidet System.IO.Ports Abhängigkeit komplett)
/// 
/// Setup:
///   1. Als Component auf ein leeres GameObject ("SensorHub") legen
///   2. Im Inspector konfigurieren
///   3. Python GPS-Script starten: python gps_reader.py
///   4. Von anderen Scripts: SensorManager.Instance.GetRenderTexture() etc.
/// </summary>
public class SensorManager : MonoBehaviour
{
    // =====================================================================
    // SINGLETON
    // =====================================================================
    public static SensorManager Instance { get; private set; }

    // =====================================================================
    // INSPECTOR
    // =====================================================================

    [Header(" Kamera-Quelle ")]
    [Tooltip("True = Echte Webcam. False = Virtuelle Unity-Kamera (Simulation).")]
    [SerializeField] private bool useRealWebcam = true;

    [Header(" Webcam Settings ")]
    [Tooltip("Name der Webcam (leer = erste verfügbare)")]
    [SerializeField] private string webcamName = "";

    [Tooltip("Gewünschte Breite")]
    [SerializeField] private int requestedWidth = 1280;

    [Tooltip("Gewünschte Höhe")]
    [SerializeField] private int requestedHeight = 720;

    [Tooltip("Gewünschte FPS")]
    [SerializeField] private int requestedFps = 30;

    [Header(" RenderTexture für YOLO ")]
    [Tooltip("Die RenderTexture die YOLO liest (z.B. VirtuelleCameraRT)")]
    [SerializeField] private RenderTexture targetRenderTexture;

    [Header(" GPS Settings (UDP Empfang) ")]
    [Tooltip("Port auf dem die GPS-Daten vom Python-Script empfangen werden")]
    [SerializeField] private int gpsUdpPort = 5010;

    // =====================================================================
    // PRIVATE FIELDS
    // =====================================================================

    // Webcam
    private WebCamTexture _webcamTexture;
    private Texture2D _currentFrame;
    private Color32[] _pixelBuffer;
    private bool _webcamReady;
    private RenderTexture _renderTexture;

    // GPS (empfangen per UDP)
    private UdpClient _gpsUdpClient;
    private Thread _gpsThread;
    private volatile bool _gpsRunning;

    private readonly object _gpsLock = new object();
    private double _latitude;
    private double _longitude;
    private double _speed;
    private double _course;
    private double _altitude;
    private bool _gpsFix;
    private int _satellites;
    private DateTime _gpsTimestamp = DateTime.MinValue;

    // =====================================================================
    // UNITY LIFECYCLE
    // =====================================================================

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("[SensorManager] Doppelte Instanz — wird zerstört.");
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    private void Start()
    {
        if (useRealWebcam)
        {
            InitializeWebcam();
            Debug.Log("[SensorManager] Modus: ECHTE WEBCAM");
        }
        else
        {
            Debug.Log("[SensorManager] Modus: VIRTUELLE KAMERA");
        }
        InitializeGpsReceiver();
    }

    private void LateUpdate()
    {
        if (useRealWebcam)
        {
            UpdateWebcamFrame();
        }
    }

    private void OnDestroy()
    {
        ShutdownWebcam();
        ShutdownGpsReceiver();
    }

    private void OnApplicationQuit()
    {
        ShutdownGpsReceiver();
    }

    // =====================================================================
    // PUBLIC GETTERS
    // =====================================================================

    public bool IsUsingRealWebcam() => useRealWebcam;

    public bool IsWebcamReady()
    {
        if (!useRealWebcam) return true;
        return _webcamReady && _webcamTexture != null && _webcamTexture.isPlaying;
    }

    /// <summary>RenderTexture für YOLO — funktioniert in beiden Modi.</summary>
    public RenderTexture GetRenderTexture()
    {
        return useRealWebcam ? _renderTexture : targetRenderTexture;
    }

    /// <summary>Webcam-Bild als Texture2D (nur im Webcam-Modus).</summary>
    public Texture2D GetCurrentFrame()
    {
        if (!useRealWebcam || !_webcamReady) return null;
        if (_webcamTexture == null || !_webcamTexture.isPlaying) return null;
        return _currentFrame;
    }

    public byte[] GetCurrentFrameRawBytes()
    {
        if (!_webcamReady || _currentFrame == null) return null;
        return _currentFrame.GetRawTextureData();
    }

    public Color32[] GetCurrentFramePixels() => _pixelBuffer;

    public WebCamTexture GetWebCamTexture() => _webcamTexture;

    public Vector2Int GetWebcamResolution()
    {
        if (_webcamTexture == null) return Vector2Int.zero;
        return new Vector2Int(_webcamTexture.width, _webcamTexture.height);
    }

    public GpsData GetGpsData()
    {
        lock (_gpsLock)
        {
            return new GpsData(
                _latitude, _longitude, _speed, _course,
                _altitude, _gpsFix, _satellites, _gpsTimestamp
            );
        }
    }

    public double GetLatitude()  { lock (_gpsLock) return _latitude; }
    public double GetLongitude() { lock (_gpsLock) return _longitude; }
    public double GetSpeed()     { lock (_gpsLock) return _speed; }
    public double GetCourse()    { lock (_gpsLock) return _course; }
    public bool HasGpsFix()      { lock (_gpsLock) return _gpsFix; }

    // =====================================================================
    // WEBCAM
    // =====================================================================

    private void InitializeWebcam()
    {
        WebCamDevice[] devices = WebCamTexture.devices;
        Debug.Log($"[SensorManager] {devices.Length} Webcam(s) gefunden:");
        for (int i = 0; i < devices.Length; i++)
            Debug.Log($"  [{i}] {devices[i].name}");

        if (devices.Length == 0)
        {
            Debug.LogError("[SensorManager] Keine Webcam gefunden!");
            return;
        }

        string camName = string.IsNullOrEmpty(webcamName) ? devices[0].name : webcamName;
        Debug.Log($"[SensorManager] Verwende Webcam: {camName}");

        _webcamTexture = new WebCamTexture(camName, requestedWidth, requestedHeight, requestedFps);
        _webcamTexture.Play();
        _currentFrame = new Texture2D(requestedWidth, requestedHeight, TextureFormat.RGB24, false);
    }

    private void UpdateWebcamFrame()
    {
        if (_webcamTexture == null || !_webcamTexture.isPlaying) return;
        if (_webcamTexture.width < 100) return;

        if (!_webcamReady)
        {
            int w = _webcamTexture.width;
            int h = _webcamTexture.height;

            _currentFrame.Reinitialize(w, h);
            _pixelBuffer = new Color32[w * h];

            if (targetRenderTexture != null)
            {
                _renderTexture = targetRenderTexture;
                Debug.Log($"[SensorManager] Verwende RenderTexture: " +
                          $"{_renderTexture.name} ({_renderTexture.width}x{_renderTexture.height})");
            }
            else
            {
                _renderTexture = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
                _renderTexture.name = "WebcamRT";
                _renderTexture.Create();
                Debug.Log($"[SensorManager] Neue RenderTexture: {w}x{h}");
            }

            _webcamReady = true;
            Debug.Log($"[SensorManager] Webcam bereit: {w}x{h} @ {_webcamTexture.requestedFPS}fps");
        }

        if (!_webcamTexture.didUpdateThisFrame) return;

        Graphics.Blit(_webcamTexture, _renderTexture);

        _webcamTexture.GetPixels32(_pixelBuffer);
        _currentFrame.SetPixels32(_pixelBuffer);
        _currentFrame.Apply();
    }

    private void ShutdownWebcam()
    {
        if (_webcamTexture != null && _webcamTexture.isPlaying)
        {
            _webcamTexture.Stop();
            Debug.Log("[SensorManager] Webcam gestoppt.");
        }

        if (_renderTexture != null && targetRenderTexture == null)
        {
            _renderTexture.Release();
            Destroy(_renderTexture);
        }
    }

    // =====================================================================
    // GPS — Empfängt JSON per UDP von externem Python-Script
    // =====================================================================

    private void InitializeGpsReceiver()
    {
        try
        {
            _gpsUdpClient = new UdpClient(gpsUdpPort);
            _gpsRunning = true;

            _gpsThread = new Thread(GpsReceiveLoop)
            {
                IsBackground = true,
                Name = "GPS_UDP_Receiver"
            };
            _gpsThread.Start();

            Debug.Log($"[SensorManager] GPS UDP Empfänger gestartet auf Port {gpsUdpPort}");
            Debug.Log("[SensorManager] Starte Python GPS-Script: python gps_reader.py");
        }
        catch (Exception e)
        {
            Debug.LogError($"[SensorManager] GPS UDP Fehler: {e.Message}");
        }
    }

    private void GpsReceiveLoop()
    {
        IPEndPoint remoteEp = new IPEndPoint(IPAddress.Any, 0);

        while (_gpsRunning)
        {
            try
            {
                byte[] data = _gpsUdpClient.Receive(ref remoteEp);
                string json = Encoding.UTF8.GetString(data);
                ParseGpsJson(json);
            }
            catch (SocketException)
            {
                // Normal bei Timeout oder Shutdown
            }
            catch (Exception e)
            {
                if (_gpsRunning)
                    Debug.LogWarning($"[GPS] Empfangsfehler: {e.Message}");
            }
        }
    }

    /// <summary>
    /// Parst das JSON vom Python GPS-Script.
    /// Format: {"lat":48.208,"lon":16.372,"spd":5.2,"crs":180.0,"alt":160.0,"fix":true,"sat":8}
    /// </summary>
    private void ParseGpsJson(string json)
    {
        try
        {
            // Einfaches manuelles JSON-Parsing (kein JsonUtility nötig für flache Structs)
            double lat = ExtractJsonDouble(json, "lat");
            double lon = ExtractJsonDouble(json, "lon");
            double spd = ExtractJsonDouble(json, "spd");
            double crs = ExtractJsonDouble(json, "crs");
            double alt = ExtractJsonDouble(json, "alt");
            bool fix = ExtractJsonBool(json, "fix");
            int sat = ExtractJsonInt(json, "sat");

            lock (_gpsLock)
            {
                _latitude = lat;
                _longitude = lon;
                _speed = spd;
                _course = crs;
                _altitude = alt;
                _gpsFix = fix;
                _satellites = sat;
                _gpsTimestamp = DateTime.UtcNow;
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[GPS] JSON Parse-Fehler: {e.Message}");
        }
    }

    // Einfache JSON-Extraktion ohne externe Abhängigkeiten
    private static double ExtractJsonDouble(string json, string key)
    {
        string pattern = $"\"{key}\":";
        int idx = json.IndexOf(pattern, StringComparison.Ordinal);
        if (idx < 0) return 0;
        idx += pattern.Length;
        int end = json.IndexOfAny(new[] { ',', '}' }, idx);
        if (end < 0) return 0;
        string val = json.Substring(idx, end - idx).Trim();
        if (double.TryParse(val, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double result))
            return result;
        return 0;
    }

    private static bool ExtractJsonBool(string json, string key)
    {
        string pattern = $"\"{key}\":";
        int idx = json.IndexOf(pattern, StringComparison.Ordinal);
        if (idx < 0) return false;
        idx += pattern.Length;
        return json.Substring(idx).TrimStart().StartsWith("true");
    }

    private static int ExtractJsonInt(string json, string key)
    {
        return (int)ExtractJsonDouble(json, key);
    }

    private void ShutdownGpsReceiver()
    {
        _gpsRunning = false;
        _gpsUdpClient?.Close();

        if (_gpsThread is { IsAlive: true })
            _gpsThread.Join(2000);

        Debug.Log("[SensorManager] GPS Empfänger gestoppt.");
    }
}

// =====================================================================
// GPS DATA STRUCT
// =====================================================================

[Serializable]
public readonly struct GpsData
{
    public readonly double latitude;
    public readonly double longitude;
    public readonly double speed;
    public readonly double course;
    public readonly double altitude;
    public readonly bool hasFix;
    public readonly int satellites;
    public readonly DateTime timestamp;

    public GpsData(double latitude, double longitude, double speed,
                   double course, double altitude, bool hasFix,
                   int satellites, DateTime timestamp)
    {
        this.latitude = latitude;
        this.longitude = longitude;
        this.speed = speed;
        this.course = course;
        this.altitude = altitude;
        this.hasFix = hasFix;
        this.satellites = satellites;
        this.timestamp = timestamp;
    }

    public override string ToString()
    {
        return $"GPS [Fix:{hasFix}] Lat:{latitude:F8} Lon:{longitude:F8} " +
               $"Spd:{speed:F2}km/h Sats:{satellites}";
    }
}