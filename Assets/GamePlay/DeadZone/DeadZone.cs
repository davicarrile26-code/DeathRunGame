using UnityEngine;

public class DeadZone : MonoBehaviour
{
    [SerializeField] private Transform _spawns;
    [SerializeField] private SpawnPointCollection _spawnPointCollection;

    private void OnTriggerEnter(Collider col)
    {
        if (!col.CompareTag("Player") ||
            _spawns == null ||
            _spawnPointCollection == null ||
            _spawns.childCount == 0)
            return;

        int point = Mathf.Clamp(
            _spawnPointCollection._currentActivePoint, 0, _spawns.childCount - 1);

        CharacterController controller = col.GetComponent<CharacterController>();
        bool wasEnabled = controller != null && controller.enabled;

        if (controller != null)
            controller.enabled = false;

        col.transform.position = _spawns.GetChild(point).position;

        if (controller != null)
            controller.enabled = wasEnabled;
    }
}
