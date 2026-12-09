using UnityEngine;
using TMPro;

public class Speedometer : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI label;

    public void GetTargetVelocity(float speed)
    {
        if (label != null && speed > 0f)
            label.text = speed.ToString("F1").Replace(",", "");
    }
}
