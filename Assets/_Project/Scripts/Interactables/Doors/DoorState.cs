/// <summary>
/// All syncable door state lives here — and ONLY here.
///
/// Multiplayer migration (NGO example):
///   1. Make your door inherit NetworkBehaviour instead of MonoBehaviour.
///   2. Replace the private DoorState field with:
///        private NetworkVariable<DoorState> _netState = new();
///   3. Change RequestStateChange() to a ServerRpc that writes _netState.Value.
///   4. Subscribe to _netState.OnValueChanged → call ApplyState(newState).
///   5. Done. No other logic changes needed.
///
/// For INetworkSerializable support add:
///   public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
///   {
///       s.SerializeValue(ref isOpen);
///       s.SerializeValue(ref isLocked);
///       s.SerializeValue(ref isGrabbed);
///       s.SerializeValue(ref grabberID);
///       s.SerializeValue(ref angle);
///   }
/// and implement INetworkSerializable on the struct.
/// </summary>
[System.Serializable]
public struct DoorState
{
    /// <summary>Whether the door is in its open position (AnimatedDoor only).</summary>
    public bool  isOpen;

    /// <summary>Whether the door is locked.</summary>
    public bool  isLocked;

    /// <summary>Whether a player is currently grabbing the door (PhysicsDoor / DragDoor).</summary>
    public bool  isGrabbed;

    /// <summary>
    /// ID of the player currently grabbing this door.
    /// -1 = nobody. In multiplayer this becomes the NetworkObjectId or clientId.
    /// </summary>
    public int   grabberID;

    /// <summary>
    /// Current rotation angle in degrees (PhysicsDoor / DragDoor).
    /// Not used by AnimatedDoor — it drives rotation via coroutine.
    /// </summary>
    public float angle;

    // ── Convenience constructors ──────────────────────────────────────────

    public static DoorState Default => new DoorState
    {
        isOpen    = false,
        isLocked  = false,
        isGrabbed = false,
        grabberID = -1,
        angle     = 0f,
    };

    public static DoorState Locked => new DoorState
    {
        isOpen    = false,
        isLocked  = true,
        isGrabbed = false,
        grabberID = -1,
        angle     = 0f,
    };
}
