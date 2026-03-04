using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

namespace Serial
{
    public class UDPSender : MonoBehaviour
    {
        // ===== Einstellungen (im Inspector sichtbar) =====
        public int port = 7001;
        public string targetIP = "127.0.0.1";

        // ===== Referenz zum KI-Script (im Inspector zuweisen) =====
        [Tooltip("Das GameObject das die KI-Steuerung hat (ISteeringProvider)")]
        public ISteeringProvider steeringSource;

        // ===== Intern =====
        private UdpClient _udpClient;
        private IPEndPoint _endPoint;
        private ISteeringProvider _provider;
        private YOLODetector _detector;


        // Start is called once before the first execution of Update after the MonoBehaviour is created
        void Start()
        {
            // UDP aufbauen
            _udpClient = new UdpClient();
            _endPoint = new IPEndPoint(IPAddress.Parse(targetIP), port);

            // KI-Script finden
            _detector = FindFirstObjectByType<YOLODetector>();


            Debug.Log("[UDPSender] Sende an " + targetIP + ":" + port);
        }

        // Update is called once per frame
        void Update()
        {

            // Falls Provider, detecotor noch nicht gefunden, nochmal suchen
            if (_detector == null) return;

            
            List<BoundingBox> detections = _detector.GetDetections();

            string json = JsonUtility.ToJson(new DetectionWrapper { detections = detections });
            byte[] data = Encoding.UTF8.GetBytes(json);
            byte[] test = {1};
            

            try
            {
                _udpClient.Send(data, data.Length, _endPoint);
                _udpClient.Send(test, data.Length, _endPoint);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[UDPSender] Sendefehler: " + e.Message);
            }
            
            
            /*
            // Getter aufrufen
            float rudder = Mathf.Clamp(_provider.GetRudder(), -1f, 1f);
            float speed = Mathf.Clamp(_provider.GetSpeed(), -1f, 1f);

            // JSON bauen und senden
            string json = string.Format(
                "{{\"rudder\":{0:F4},\"speed\":{1:F4}}}",
                rudder, speed
            );

            byte[] data = Encoding.UTF8.GetBytes(json);

            try
            {
                _udpClient.Send(data, data.Length, _endPoint);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[UDPSender] Sendefehler: " + e.Message);
            }
            */
        }
        [System.Serializable]
        private class DetectionWrapper
        {
            public List<BoundingBox> detections;
        }

        void OnDestroy()
        {
            if (_udpClient != null)
            {
                _udpClient.Close();
            }
        }
        private void FindProvider()
        {
            /*
            // Option 1: Auf dem im Inspector zugewiesenen GameObject
            if (steeringSource != null)
            {
                _provider = steeringSource.GetComponent<ISteeringProvider>();
                if (_provider != null)
                {
                    Debug.Log("[UDPSender] Provider gefunden auf: " + steeringSource.name);
                    return;
                }
            }

            // Option 2: Automatisch in der Szene suchen
            MonoBehaviour[] allScripts = FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None);
            foreach (MonoBehaviour script in allScripts)
            {
                if (script is ISteeringProvider found)
                {
                    _provider = found;
                    Debug.Log("[UDPSender] Provider automatisch gefunden: " + script.GetType().Name);
                    return;
                }
            }

            Debug.LogWarning("[UDPSender] Kein ISteeringProvider gefunden! " +
                             "Stelle sicher dass dein KI-Script ISteeringProvider implementiert.");
                             */
        }
    }
}