using System.Collections.Generic;

namespace LazyCat.PerformanceSystem
{
    /// <summary>
    /// Implement this interface for your netcode package and register it via
    /// PerformanceMonitor.RegisterNetworkProvider(yourProvider).
    ///
    /// Example (NGO):
    ///   public class NGOStatsProvider : INetworkStatsProvider { ... }
    ///   PerformanceMonitor.RegisterNetworkProvider(new NGOStatsProvider());
    ///
    /// Example (Mirror):
    ///   public class MirrorStatsProvider : INetworkStatsProvider { ... }
    ///   PerformanceMonitor.RegisterNetworkProvider(new MirrorStatsProvider());
    ///
    /// Called once per update interval — keep it cheap (read cached values, not compute).
    /// </summary>
    public interface INetworkStatsProvider
    {
        /// <summary>Return fresh stats each call. All fields have safe defaults.</summary>
        NetworkStatsData GetStats();
    }

    /// <summary>
    /// All network stats shown in the Network panel.
    /// Fill only the fields your SDK supports — leave the rest at default.
    /// </summary>
    public struct NetworkStatsData
    {
        // ── Connection ────────────────────────────────────────────────────
        /// <summary>true = actively connected to a session.</summary>
        public bool   IsConnected;

        /// <summary>Host / Server / Client / Offline etc.</summary>
        public string Role;

        // ── Latency ───────────────────────────────────────────────────────
        /// <summary>Round-trip time to server in milliseconds. -1 = unknown.</summary>
        public int PingMs;

        /// <summary>Packet loss percentage 0-100. -1 = unknown.</summary>
        public float PacketLossPct;

        // ── Throughput ────────────────────────────────────────────────────
        /// <summary>Bytes received per second.</summary>
        public float BytesInPerSec;

        /// <summary>Bytes sent per second.</summary>
        public float BytesOutPerSec;

        /// <summary>Packets received per second.</summary>
        public float PacketsInPerSec;

        /// <summary>Packets sent per second.</summary>
        public float PacketsOutPerSec;

        // ── Session ───────────────────────────────────────────────────────
        /// <summary>Number of connected players/clients. -1 = unknown.</summary>
        public int ConnectedPlayers;

        /// <summary>Current session/room/lobby name. null = unknown.</summary>
        public string SessionName;

        // ── Custom ────────────────────────────────────────────────────────
        /// <summary>
        /// Up to 4 extra key-value pairs shown at the bottom of the panel.
        /// Use for SDK-specific stats (e.g. "Ownership", "Tick Rate", "Region").
        /// </summary>
        public List<(string Key, string Value)> CustomStats;

        /// <summary>Returns a zeroed struct with safe defaults.</summary>
        public static NetworkStatsData Default => new NetworkStatsData
        {
            IsConnected    = false,
            Role           = "Offline",
            PingMs         = -1,
            PacketLossPct  = -1f,
            ConnectedPlayers = -1,
        };
    }
}
