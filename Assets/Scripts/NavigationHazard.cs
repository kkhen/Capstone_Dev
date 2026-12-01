using UnityEngine;

/// <summary>A manually verified building hazard, editable inside its floor prefab.</summary>
[DisallowMultipleComponent]
public sealed class NavigationHazard : MonoBehaviour
{
    [Tooltip("Enable only after positioning this marker at the measured physical hazard.")]
    [SerializeField] private bool locationConfirmed;
    [TextArea(2, 4)] [SerializeField] private string message = "Change in floor level ahead. Watch your step.";
    [Min(0.5f)] [SerializeField] private float warningDistance = 3;
    [Tooltip("How close the navigation path must pass to this marker (metres).")]
    [Min(0.1f)] [SerializeField] private float pathProximity = 1.25f;
    [Min(0.1f)] [SerializeField] private float exitBuffer = 0.75f;

    public bool IsConfirmed => locationConfirmed && isActiveAndEnabled && !string.IsNullOrWhiteSpace(message);
    public string Message => message;
    public float WarningDistance => warningDistance;
    public float PathProximity => pathProximity;
    public float ExitBuffer => exitBuffer;

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = locationConfirmed ? new Color(1, 0.65f, 0.1f) : Color.gray;
        Gizmos.DrawWireCube(transform.position, new Vector3(0.4f, 0.4f, 0.4f));
        Vector3 previous = transform.position + Vector3.right * warningDistance;
        for (int i = 1; i <= 48; i++)
        {
            float angle = i * Mathf.PI * 2 / 48;
            Vector3 next = transform.position + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * warningDistance;
            Gizmos.DrawLine(previous, next);
            previous = next;
        }
    }
}
