using UnityEngine;

public class VehicleDoor : MonoBehaviour
{
    [SerializeField] private float openAngle = 55f;
    [SerializeField] private float turnSpeed = 120f;
    [SerializeField] private float outwardAngle = 20f;

	private Quaternion closeRotation;
    private Quaternion openRotation;
    private bool isOpen;

	private void Awake()
	{
        closeRotation = transform.localRotation;
		openRotation = closeRotation * Quaternion.AngleAxis(outwardAngle, Vector3.up) * Quaternion.AngleAxis(openAngle, Vector3.right);
	}

    private void Update()
    {
        Quaternion target = isOpen ? openRotation : closeRotation;
        transform.localRotation = Quaternion.RotateTowards(transform.localRotation, target, turnSpeed * Time.deltaTime);
	}

    public void setOpen(bool open)
    {
        isOpen = open;
	}

    [ContextMenu("Toggle Door")]
    private void ToggleDoor()
    {
        setOpen(!isOpen);
	}
}

