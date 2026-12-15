using System;
using UnityEngine;

// Precomputes data for animation selection and adaptation to required specifications
[CreateAssetMenu(menuName = "Parkour/Motion Profile")]
public class ParkourMotionProfile : ScriptableObject
{
    public AnimationClip clip;
    public Avatar avatar;
    public string stateName;
    public float minHeight;
    public float maxHeight;
    public float gripStart;
    public float gripEnd;
    public bool leftHand;
    public bool rightHand;
    public float forwardWarpStart;
    public float leftFootPlant = 1f;
    public float rightFootPlant = 1f;
    public float leftSole;
    public float rightSole;
    [Header("Contact adjustments (metres)")]
    public float landingClearance = 0.025f;
    public float handEdgeOffset = -0.025f;
    public float handSurfaceOffset = 0.006f;
    public float footSurfaceOffset = 0.015f;
	// Prepared data
	[HideInInspector] public Sample[] samples;

	// Sample the reference grip pose shortly after the initial hand contact begins.
	public float GripTime => Mathf.Clamp01(gripStart + 0.08f);

	// Represents a sampled animation pose containing body positions, hand rotations and contact data at a specific point in time.
	[Serializable]
    public struct Sample
    {
        public Vector3 root, hips, head, leftFoot, rightFoot, leftHand, rightHand;
        public Vector3 leftContact, rightContact;
        public Quaternion leftHandRotation, rightHandRotation;
        public float[] frontContour;
    }

    public float MaxForwardBelow(float time, float height)
    {
        int frame = Mathf.Clamp(Mathf.RoundToInt(time * (samples.Length - 1)), 0, samples.Length - 1);
        float[] contour = samples[frame].frontContour;

        if (contour == null || contour.Length == 0) return float.NegativeInfinity;

        int bin = Mathf.Clamp(Mathf.FloorToInt((height + 0.2f) / 0.025f), -1, contour.Length - 1);
        float front = float.NegativeInfinity;

        for (int i = 0; i <= bin; i++) front = Mathf.Max(front, contour[i]);
        return front;
    }

    public Sample Evaluate(float time)
    {
        float index = Mathf.Clamp01(time) * (samples.Length - 1);
        int a = Mathf.FloorToInt(index);
        int b = Mathf.Min(a + 1, samples.Length - 1);
        float t = index - a;

        return new Sample {
            root = Vector3.Lerp(samples[a].root, samples[b].root, t),
            hips = Vector3.Lerp(samples[a].hips, samples[b].hips, t),
            head = Vector3.Lerp(samples[a].head, samples[b].head, t),
            leftFoot = Vector3.Lerp(samples[a].leftFoot, samples[b].leftFoot, t),
            rightFoot = Vector3.Lerp(samples[a].rightFoot, samples[b].rightFoot, t),
            leftHand = Vector3.Lerp(samples[a].leftHand, samples[b].leftHand, t),
            rightHand = Vector3.Lerp(samples[a].rightHand, samples[b].rightHand, t),
            leftContact = Vector3.Lerp(samples[a].leftContact, samples[b].leftContact, t),
            rightContact = Vector3.Lerp(samples[a].rightContact, samples[b].rightContact, t),
            leftHandRotation = Quaternion.Slerp(samples[a].leftHandRotation, samples[b].leftHandRotation, t),
            rightHandRotation = Quaternion.Slerp(samples[a].rightHandRotation, samples[b].rightHandRotation, t)
        };
    }

	// Returns the vertical offset of the character's feet relative to the ground at the end of the motion.
	public float EndSoleOffset
    {
        get
        {
            Sample end = samples[samples.Length - 1];

            return Mathf.Min(end.leftFoot.y - leftSole, end.rightFoot.y - rightSole) - end.root.y;
        }
    }

	// Returns a weight value between 0 and 1 indicating how much the character should be gripping at a given time.
	public float GripWeight(float time)
    {
        if (gripEnd <= gripStart) return 0f;

        float fade = Mathf.Min(0.08f, (gripEnd - gripStart) * 0.3f);

        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(gripStart, gripStart + fade, time))
            * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(gripEnd - fade, gripEnd, time)));
    }
}
