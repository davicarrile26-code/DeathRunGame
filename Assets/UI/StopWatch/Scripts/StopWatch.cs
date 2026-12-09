using TMPro;
using UnityEngine;

public class StopWatch : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI _label;

    public bool isActive;
    public string TimerString { get; private set; }
    public float deltaTime { get; private set; }

    private void Start()
    {
        TimerString = string.Format("{0:00}:{1:00}:{2:000}", 0, 0, 0);
        if (_label != null)
            _label.text = TimerString;
    }

    private void Update()
    {
        if (!isActive)
            return;

        deltaTime += Time.deltaTime;
        UpdateTimerText(deltaTime);
    }

    private void UpdateTimerText(float timeInSeconds)
    {
        int minutes = Mathf.FloorToInt(timeInSeconds / 60f);
        int seconds = Mathf.FloorToInt(timeInSeconds % 60f);
        int milliseconds = Mathf.FloorToInt((timeInSeconds * 1000f) % 1000f);

        TimerString = string.Format(
            "{0:00}:{1:00}:{2:000}", minutes, seconds, milliseconds);

        if (_label != null)
            _label.text = TimerString;
    }
}
