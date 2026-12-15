using UnityEngine;

[RequireComponent(typeof(VehicleWheel))]
public class VehicleWheelVisual : MonoBehaviour
{
    [SerializeField] private MeshFilter tyre;
    [SerializeField] private Transform rim;
    [SerializeField] private Transform brakeCaliper;

    private VehicleWheel wheel;
    private Transform[] parts;
    private Vector3[] positionOffset;
    private Quaternion[] rotationOffset;

	private void Awake()
	{
		wheel = GetComponent<VehicleWheel>();

        parts = new Transform[] { tyre.transform, rim, brakeCaliper };
        positionOffset = new Vector3[parts.Length];
        rotationOffset = new Quaternion[parts.Length];

        Vector3 wheelCenter = tyre.transform.TransformPoint(tyre.sharedMesh.bounds.center);
        Quaternion inverseRotation = Quaternion.Inverse(transform.rotation);

        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i] == null) 
                continue;

            positionOffset[i] = inverseRotation * (parts[i].position - wheelCenter);
            rotationOffset[i] = inverseRotation * parts[i].rotation;
        }
	}

	private void LateUpdate()
	{
		wheel.GetWorldPose(out Vector3 position, out Quaternion rotation);

        Quaternion steeringRotation = transform.rotation * Quaternion.AngleAxis(wheel.steerAngle, Vector3.up);

        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i] == null)
                continue;

            Quaternion partRotation = i == 2 ? steeringRotation : rotation;
            parts[i].SetPositionAndRotation(position + partRotation * positionOffset[i], partRotation * rotationOffset[i]);
        }
	}
}
