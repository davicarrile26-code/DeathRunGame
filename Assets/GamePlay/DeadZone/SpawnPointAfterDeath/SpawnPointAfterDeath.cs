using System;
using UnityEngine;

public class SpawnPointAfterDeath : MonoBehaviour
{
    public Action<int> GetNumberPoint;
    public int NumberPoint;

    private void OnTriggerEnter(Collider col)
    {
        if (col.CompareTag("Player"))
            GetNumberPoint?.Invoke(NumberPoint);
    }
}
