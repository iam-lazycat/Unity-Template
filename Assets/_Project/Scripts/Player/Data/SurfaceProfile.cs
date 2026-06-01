using UnityEngine;

[CreateAssetMenu(menuName = "Audio/Surface Profile")]
public class SurfaceProfile : ScriptableObject
{
    public string[] footstepKeys;
    public string[] landingKeys;
    public string[] jumpKeys;

    public string GetRandom(string[] arr, string fallback = null)
    {
        if (arr == null || arr.Length == 0) return fallback;
        return arr[Random.Range(0, arr.Length)];
    }
}