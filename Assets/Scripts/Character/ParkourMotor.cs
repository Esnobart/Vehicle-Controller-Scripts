using UnityEngine;

// Live Animator displacement drives movement. Cached poses predict clearance and contact corrections.
public sealed class ParkourMotor
{
    public enum TraversalPhase { Idle, Aligning, Reaching, Supporting, Transferring, Recovering }

    const float BodyRadiusRatio = 0.34f;
    const float PelvisLiftRatio = 0.15f;
    const float CollisionMargin = 0.015f;
    const float ColliderChangeTolerance = 0.005f;
    static readonly AvatarIKGoal[] IKGoals={AvatarIKGoal.LeftHand,AvatarIKGoal.RightHand,AvatarIKGoal.LeftFoot,AvatarIKGoal.RightFoot};
    readonly Transform player;
    readonly CapsuleCollider controller;
    readonly Rigidbody body;
    RigidbodyInterpolation previousInterpolation;
    CollisionDetectionMode previousDetection;
    readonly Animator animator;
    readonly ParkourMotionProfile[] motions;
    readonly Transform hips, head;
    readonly Collider[] overlaps = new Collider[64];
    readonly RaycastHit[] hits = new RaycastHit[64];
    ParkourMotionProfile motion;
    Quaternion facing;
    Vector3 start, visualStart, edge, inward, target, originalVisualLocal;
    float verticalScale, forwardScale, elapsed, progress;
    float savedHeight, savedRadius;
    Vector3 savedCenter;
    bool entered, restorePending;
    bool beganAirborne;
    float handoffTime;
    Vector3 handoffOffset;
    Vector3 nativeRoot, previousWarpOffset;
    Vector3 endRoot;
    ParkourMotionProfile.Sample gripPose;
    int stateHash;

    public bool IsActive { get; private set; }
    public bool JustFinished { get; private set; }
    public ParkourMotionProfile ActiveMotion => motion;
    public float Progress => progress;
    public string LastRejection { get; private set; }
	// The current phase of the traversal, which can be used to determine what actions are allowed or what animations to play.
	public TraversalPhase Phase
    {
        get
        {
            if (!IsActive) return restorePending || handoffTime > 0f ? TraversalPhase.Recovering : TraversalPhase.Idle;
            if (!entered) return TraversalPhase.Aligning;
            if (motion.leftHand && progress < motion.GripTime) return TraversalPhase.Reaching;
            if (motion.leftHand && progress < motion.gripEnd) return TraversalPhase.Supporting;
            return TraversalPhase.Transferring;
        }
    }

    public float GroundHeight()
    {
        Bounds bounds = controller.bounds;
        Vector3 feet = new Vector3(bounds.center.x, bounds.min.y,bounds.center.z);

        return Ray(feet + Vector3.up * 0.15f, Vector3.down, 0.35f, out RaycastHit hit) ? hit.point.y : feet.y;
    }
    float BodyRadius => Mathf.Min(savedRadius, animator.humanScale * BodyRadiusRatio);
    float QueryRadius => BodyRadius + CollisionMargin;

    int CollisionMask
    {
        get
        {
            int mask = controller.includeLayers.value;
            for (int layer = 0; layer < 32; layer++)
                if (!Physics.GetIgnoreLayerCollision(player.gameObject.layer, layer)) mask |= 1 << layer;
            return mask & ~controller.excludeLayers.value;
        }
    }

    public ParkourMotor(Transform player, CapsuleCollider controller, Animator animator)
    {
        this.player = player;
        this.controller = controller;
        body = controller.GetComponent<Rigidbody>();
        this.animator = animator;
        hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        head = animator.GetBoneTransform(HumanBodyBones.Head);
        motions = Resources.LoadAll<ParkourMotionProfile>("Parkour");
        originalVisualLocal = animator.transform.localPosition;
    }

    public void Tick(float deltaTime)
    {
        JustFinished = false;
        if (handoffTime > 0f)
        {
            handoffTime = Mathf.Max(0f, handoffTime - deltaTime);
            animator.transform.localPosition = originalVisualLocal + handoffOffset * (handoffTime / 0.12f);
        }
        if (restorePending) TryRestoreController();
        if (!IsActive) return;
        elapsed += deltaTime;
        if (!animator.isActiveAndEnabled || !controller.enabled || elapsed > motion.clip.length * 3f + 1f)
            Finish(false);
    }

    public bool TryStart(LayerMask eligibleLayers, float distance, float minHeight, float maxHeight,
        float groundY, bool airborne)
    {
        if (Phase != TraversalPhase.Idle || motions.Length == 0) return false;

        Bounds bounds = controller.bounds;
        Vector3 feet = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);

        if (!Ray(feet + Vector3.up * 0.15f, player.forward, distance, out RaycastHit wall)
            || (eligibleLayers.value & (1 << wall.collider.gameObject.layer)) == 0
            || Mathf.Abs(wall.normal.y) > 0.2f) 
            return false;

        inward = Vector3.ProjectOnPlane(-wall.normal, Vector3.up).normalized;

        if (Vector3.Dot(player.forward, inward) < 0.7f) return false;

        float inset = Mathf.Max(0.18f, animator.humanScale * 0.45f);
        Vector3 topOrigin = feet + inward * (Vector3.Dot(wall.point-feet,inward) + inset);
        topOrigin.y = groundY + maxHeight + 0.15f;

        if (!Ray(topOrigin, Vector3.down, maxHeight + 0.3f, out RaycastHit top)
            || top.normal.y < 0.95f || (eligibleLayers.value & (1 << top.collider.gameObject.layer)) == 0
            || top.point.y - groundY > maxHeight + 0.01f || top.point.y - groundY < minHeight) 
            return false;

        savedHeight = controller.height;
        savedRadius = controller.radius;
        savedCenter = controller.center;
        facing = Quaternion.LookRotation(inward);
        start = player.position;
        visualStart = animator.transform.position;
        edge = top.point - inward * inset;
        float rise = top.point.y - visualStart.y;
        float reachTolerance = airborne
            ? Mathf.Clamp(body.linearVelocity.y * Time.fixedDeltaTime * .55f, .03f, .10f)
            : .03f;
        float nearestScore = float.PositiveInfinity;
        ParkourMotionProfile selected = null;
        foreach (ParkourMotionProfile candidate in motions)
        {
            if (candidate == null || candidate.clip == null || candidate.avatar != animator.avatar || candidate.samples == null || candidate.samples.Length < 2
                || rise < candidate.minHeight || rise > candidate.maxHeight
                || !animator.HasState(0, Animator.StringToHash(candidate.stateName))) 
                continue;

            Vector3 candidateEnd = candidate.Evaluate(1f).root;

            if (Mathf.Abs(candidateEnd.y) < 0.001f || Mathf.Abs(candidateEnd.z) < 0.001f) continue;
            float gripY=candidate.Evaluate(candidate.GripTime).leftContact.y;
            // Start hanging clips when the jump brings the wrists to the edge.
            float gripDifference = rise + candidate.handSurfaceOffset - gripY;

            if (airborne && (!candidate.leftHand || Mathf.Abs(gripDifference) > reachTolerance)) continue;
            if (!airborne && candidate.leftHand && (gripDifference>(candidate.rightHand?0.025f:0.035f)
                || gripDifference < -0.15f))
                continue;

            float nativeHeight = candidate.Evaluate(1f).root.y + candidate.EndSoleOffset;
            float score = Mathf.Abs(rise - nativeHeight);

            if (score < nearestScore) { nearestScore = score; selected = candidate; }
        }

        if (selected == null) return false;

        motion = selected;
        LastRejection = motion.name;
        ParkourMotionProfile.Sample end = motion.Evaluate(1f);
        endRoot = end.root;
        gripPose = motion.Evaluate(motion.GripTime);
        beganAirborne = airborne;
        target = top.point + Vector3.up * motion.landingClearance;
        target.y -= motion.EndSoleOffset;
        verticalScale = (target.y - visualStart.y) / end.root.y;
        Vector3 endDelta = Quaternion.Inverse(facing) * (target - visualStart);
        forwardScale = endDelta.z / end.root.z;

        if (verticalScale < 0.55f || verticalScale > 1.65f || forwardScale < 0.4f || forwardScale > 3.5f) return false;
        if (!Support(top.point, inset * 0.75f)) { LastRejection += ": support"; return false; }
        if (!ValidatePath()) return false;

        // The checked traversal path owns the body only for the duration of the clip.
        previousInterpolation = body.interpolation;
        previousDetection = body.collisionDetectionMode;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        body.interpolation = RigidbodyInterpolation.None;
        body.linearVelocity = Vector3.zero;
        body.isKinematic = true;
        body.rotation = facing;
        player.rotation = facing;
        originalVisualLocal = animator.transform.localPosition;
        stateHash = Animator.StringToHash(motion.stateName);
        entered = false;
        elapsed = progress = 0f;
        nativeRoot = previousWarpOffset = Vector3.zero;
        IsActive = true;
        animator.ResetTrigger("Jump");
        animator.SetBool("Moving", false);
        animator.SetBool("Sprinting", false);
        animator.SetBool("Grounded", false);
        animator.SetFloat("HorizontalSpeed", 0f);
        animator.SetFloat("VerticalSpeed", 0f);
        animator.SetBool("Parkouring", true);
        animator.SetFloat("ParkourSpeed",0f);
        animator.CrossFadeInFixedTime(motion.stateName, 0.08f, 0, 0f);

        return true;
    }

    Vector3 PredictRootAt(float time)
    {
        Vector3 rawRoot = motion.Evaluate(time).root;

        return start + facing * (rawRoot + WarpOffset(rawRoot, time));
    }

    Vector3 WarpOffset(Vector3 rawRoot, float time)
    {
        Vector3 adjusted = AdaptLanding(rawRoot, time);
        adjusted = AdaptGrip(adjusted, time);
        adjusted = LimitForwardMotion(adjusted, time);

        return adjusted - rawRoot;
    }

    Vector3 AdaptLanding(Vector3 root, float time)
    {
        root.x -= endRoot.x * Mathf.Clamp01(root.z / endRoot.z);
        root.y *= verticalScale;
        float warp = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(motion.forwardWarpStart, 1f, time));
        root.z += endRoot.z * (forwardScale - 1f) * warp;

        return root;
    }

    Vector3 AdaptGrip(Vector3 root, float time)
    {
        if (motion.leftHand)
        {
            float gripTime=motion.GripTime;
            float handForward=gripPose.leftContact.z;
            float desired=Vector3.Dot(edge-visualStart,inward)+motion.handEdgeOffset;
            float contactOffset=Mathf.Clamp(desired-handForward,-0.2f,0.35f);
            float contactWeight=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(0f,gripTime,time))
                *(1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(motion.gripEnd,1f,time)));
            root.z+=contactOffset*contactWeight;
            float naturalContactY=gripPose.leftContact.y+gripPose.root.y*(verticalScale-1f);
            float verticalContact=edge.y+motion.handSurfaceOffset-visualStart.y-naturalContactY;
            root.y+=(beganAirborne?verticalContact:Mathf.Max(0f,verticalContact))*contactWeight;
        }
        return root;
    }

    Vector3 LimitForwardMotion(Vector3 root, float time)
    {
        // Keep the animated body outside the front face until it clears the top.
        // Hands/feet are excluded from the baked contour and use contact IK.
        float wallDistance = Vector3.Dot(edge - visualStart, inward);
        float below = edge.y - (visualStart.y + root.y) + 0.005f;
        float front = motion.MaxForwardBelow(time, below);

        if (!float.IsNegativeInfinity(front)) root.z = Mathf.Min(root.z, wallDistance - front - 0.012f);

        ParkourMotionProfile.Sample pose = motion.Evaluate(time);
        float pelvisY = pose.hips.y - pose.root.y + animator.humanScale * PelvisLiftRatio;

        if (pelvisY - QueryRadius < below)
        {
            float cross = pelvisY > below ? Mathf.Sqrt(Mathf.Max(0f, QueryRadius * QueryRadius - (pelvisY-below) * (pelvisY-below))) : QueryRadius;
            float centerZ = (pose.hips.z + pose.head.z) * 0.5f - pose.root.z;
            root.z = Mathf.Min(root.z, wallDistance - centerZ - cross - 0.006f);
        }
        return root;
    }

    void PoseCapsule(float time, out Vector3 a, out Vector3 b)
    {
        ParkourMotionProfile.Sample sample = motion.Evaluate(time);
        Vector3 origin = visualStart + PredictRootAt(time) - start;
        a = origin + facing * (sample.hips - sample.root);
        a += Vector3.up * (animator.humanScale * PelvisLiftRatio);
        b = origin + facing * (sample.head - sample.root);
        Vector3 middle = (a + b) * 0.5f;
        a.x = b.x = middle.x;
        a.z = b.z = middle.z;
    }

    bool ValidatePath()
    {
        PoseCapsule(0f, out Vector3 previousA, out Vector3 previousB);
        int count = Mathf.CeilToInt(motion.clip.length * 90f);

        for (int i = 0; i <= count; i++)
        {
            PoseCapsule((float)i / count, out Vector3 a, out Vector3 b);

            if (!Space(a, b, QueryRadius)) { LastRejection += ": pose at " + ((float)i/count).ToString("F2"); return false; }
            if (!Sweep(previousA, previousA, QueryRadius, a-previousA)
                || !Sweep(previousB, previousB, QueryRadius, b-previousB))
            { LastRejection += ": sweep at " + ((float)i/count).ToString("F2"); return false; }

            previousA = a; previousB = b;
        }
        // The normal standing controller must fit after transferring to locomotion.
        Vector3 standingRoot = target - (visualStart - start);
        standingRoot.y += motion.EndSoleOffset;
        return StandingSpace(standingRoot);
    }

    public void OnAnimatorMove(Vector3 animatorDelta)
    {
        if (!IsActive) return;

        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);

        if (animator.IsInTransition(0) && animator.GetNextAnimatorStateInfo(0).fullPathHash == stateHash)
            return;
        if (state.fullPathHash != stateHash)
        {
            if (entered || elapsed > 0.5f) Finish(false);
            return;
        }
        if(!entered)
        {
            animator.SetFloat("ParkourSpeed",1f);
            // The entry blend aligns the pose. Start consuming this clip's displacement afterwards.
            animatorDelta = Vector3.zero;
        }

        entered = true;
        progress = Mathf.Clamp01(state.normalizedTime);

        // Apply only this evaluation's native displacement and change in contact correction.
        // An external displacement is never pulled back to a recorded absolute position.
        Vector3 nextNativeRoot = nativeRoot + Quaternion.Inverse(facing) * animatorDelta;
        Vector3 nextWarpOffset = WarpOffset(nextNativeRoot, progress);
        Vector3 delta = animatorDelta + facing * (nextWarpOffset - previousWarpOffset);
        Vector3 wanted = player.position + delta;
        Vector3 a = hips.position + Vector3.up * (animator.humanScale * PelvisLiftRatio), b = head.position;
        Vector3 middle = (a + b) * 0.5f;
        a.x = b.x = middle.x; a.z = b.z = middle.z;

        if (!Space(a + delta, b + delta, QueryRadius))
        { LastRejection = "runtime pose " + a + " " + b + " delta=" + delta; 
            Finish(false); 
            return; 
        }

        UpdateBodyCollider(a, b, middle);
        if (!Sweep(a, b, BodyRadius, delta)) { LastRejection = "blocked traversal"; 
            Finish(false); 
            return; 
        }

        Place(wanted);
        nativeRoot = nextNativeRoot;
        previousWarpOffset = nextWarpOffset;

        if (state.normalizedTime >= 1f) Finish(true);
    }

    void UpdateBodyCollider(Vector3 a, Vector3 b, Vector3 middle)
    {
        float radius = BodyRadius;
        float height = Mathf.Max(radius * 2f, Mathf.Abs(b.y - a.y) + radius * 2f);
        Vector3 center = player.InverseTransformPoint(middle);

        if (Mathf.Abs(controller.radius - radius) > 0.001f) controller.radius = radius;
        if (Mathf.Abs(controller.height - height) > ColliderChangeTolerance) controller.height = height;
        if ((controller.center - center).sqrMagnitude > ColliderChangeTolerance * ColliderChangeTolerance) controller.center = center;
    }

    public void OnAnimatorIK()
    {
        if (!IsActive || !entered)
        {
            foreach (var goal in IKGoals) { 
                animator.SetIKPositionWeight(goal,0f);
                animator.SetIKRotationWeight(goal,0f);
            }
            animator.SetIKHintPositionWeight(AvatarIKHint.LeftElbow,0f);
            animator.SetIKHintPositionWeight(AvatarIKHint.RightElbow,0f);

            return;
        }
        float weight = motion.GripWeight(progress);
        ParkourMotionProfile.Sample sample = gripPose;
        SetHand(AvatarIKGoal.LeftHand, sample.leftContact, motion.leftHand ? weight : 0f);
        SetHand(AvatarIKGoal.RightHand, sample.rightContact, motion.rightHand ? weight : 0f);
        SetFoot(AvatarIKGoal.LeftFoot, HumanBodyBones.LeftFoot, motion.leftFootPlant, motion.leftSole);
        SetFoot(AvatarIKGoal.RightFoot, HumanBodyBones.RightFoot, motion.rightFootPlant, motion.rightSole);
    }

    void SetFoot(AvatarIKGoal goal, HumanBodyBones bone, float plantTime, float sole)
    {
        float weight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(plantTime - 0.1f, plantTime, progress));
        Vector3 point = animator.GetBoneTransform(bone).position;

        if (Vector3.Dot(point - edge, inward) < 0.02f || !Ray(point + Vector3.up * 0.3f,
            Vector3.down, 0.6f, out RaycastHit hit) || hit.normal.y < 0.95f || Mathf.Abs(hit.point.y-edge.y)>0.03f)
            weight = 0f;
        else 
            point = hit.point + Vector3.up * (sole + motion.footSurfaceOffset);

        animator.SetIKPositionWeight(goal, weight);
        animator.SetIKPosition(goal, point);
        Transform foot = animator.GetBoneTransform(bone);
        Transform toes = animator.GetBoneTransform(bone == HumanBodyBones.LeftFoot ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);

        if(toes != null)
        {
            Vector3 direction=toes.position-foot.position;
            Vector3 flat=Vector3.ProjectOnPlane(direction,Vector3.up);
            if (flat.sqrMagnitude>0.00001f)
            {
                animator.SetIKRotationWeight(goal,weight);
                animator.SetIKRotation(goal, Quaternion.FromToRotation(direction, flat) * foot.rotation);
            }
        }
    }

    void SetHand(AvatarIKGoal goal, Vector3 reference, float weight)
    {
        bool left = goal == AvatarIKGoal.LeftHand;
        ParkourMotionProfile.Sample pose = motion.Evaluate(progress);
        Vector3 offset = left ? pose.leftContact - pose.leftHand : pose.rightContact - pose.rightHand;
        Vector3 point = edge + facing * new Vector3(reference.x, 0f, motion.handEdgeOffset)
            + Vector3.up * motion.handSurfaceOffset - facing * offset;
        animator.SetIKRotationWeight(goal,weight);
        animator.SetIKRotation(goal,facing * (left ? pose.leftHandRotation : pose.rightHandRotation));
        var hint=left ? AvatarIKHint.LeftElbow : AvatarIKHint.RightElbow;
        animator.SetIKHintPositionWeight(hint, weight);
        animator.SetIKHintPosition(hint, edge + facing * new Vector3(reference.x * 1.7f, -animator.humanScale * 0.3f, -animator.humanScale * 0.65f));
        animator.SetIKPositionWeight(goal, weight);
        animator.SetIKPosition(goal, point);
    }

    public void Cancel()
    {
        if (IsActive) Finish(false);
        if(restorePending && !player.gameObject.activeInHierarchy) RestoreController();
        if (handoffTime>0f) {
            animator.transform.localPosition = originalVisualLocal;
            handoffTime=0f;
        }
    }

    void Finish(bool completed)
    {
        if (!IsActive) return;

        IsActive = false;
        JustFinished = true;
        animator.SetBool("Parkouring", false);
        animator.SetFloat("ParkourSpeed",1f);

        if (completed)
        {
            // Rebase the standing collider without moving the rendered character.
            Vector3 standing = player.position;
            standing.y = target.y + motion.EndSoleOffset - (visualStart.y - start.y);
            Vector3 shift = standing - player.position;
            if (StandingSpace(standing) && Sweep(hips.position, head.position, QueryRadius, shift))
            {
                Place(standing);
                animator.transform.position -= shift;
                handoffOffset = animator.transform.localPosition - originalVisualLocal;
                handoffTime = 0.12f;
            }
        }
        restorePending = true;
        TryRestoreController();
        body.isKinematic = false;
        body.collisionDetectionMode = previousDetection;
        body.interpolation = previousInterpolation;
        animator.SetBool("Grounded", completed);
    }

    // Root motion is evaluated between physics ticks. Keep the pose used by IK
    // and the rigid body at the same point after each collision-checked step.
    void Place(Vector3 position)
    {
        body.position = position;
        player.position = position;
    }

    void RestoreController()
    {
        controller.height = savedHeight;
        controller.radius = savedRadius;
        controller.center = savedCenter;
        restorePending = false;
    }

    void TryRestoreController()
    {
        if(StandingSpace(player.position)){RestoreController();return;}
        if(!controller.enabled || !player.gameObject.activeInHierarchy)return;
        Bounds bounds=controller.bounds;
        float half=Mathf.Max(0f,bounds.extents.y-controller.radius);
        Vector3 a=bounds.center-Vector3.up*half,b=bounds.center+Vector3.up*half;
        for(float distance = 0.02f; distance <= savedRadius; distance += 0.02f)
        {
            Vector3 delta = -inward * distance;
            if (!StandingSpace(player.position + delta) || !Sweep(a,b,Mathf.Max(0.01f, controller.radius - 0.005f), delta)) continue;
            Place(player.position + delta);
            if (StandingSpace(player.position)) RestoreController();
            return;
        }
    }

    bool StandingSpace(Vector3 root)
    {
        Vector3 center = root + player.rotation * savedCenter;
        float half = Mathf.Max(0f, savedHeight * 0.5f - savedRadius);
        return Space(center - Vector3.up * half, center + Vector3.up * half,
            Mathf.Max(0.01f, savedRadius - 0.01f));
    }

    bool Own(Collider collider) => collider.transform.IsChildOf(player);
    bool Space(Vector3 a, Vector3 b, float radius)
    {
        int count = Physics.OverlapCapsuleNonAlloc(a, b, radius, overlaps, CollisionMask, QueryTriggerInteraction.Ignore);
        if (count == overlaps.Length) return false;
        for (int i = 0; i < count; i++) if (!Own(overlaps[i])) return false;
        return true;
    }
    bool Sweep(Vector3 a, Vector3 b, float radius, Vector3 delta)
    {
        if (delta.sqrMagnitude < 0.000001f) return true;
        int count = Physics.CapsuleCastNonAlloc(a, b, radius, delta.normalized, hits, delta.magnitude,
            CollisionMask, QueryTriggerInteraction.Ignore);
        if (count == hits.Length) return false;
        for (int i = 0; i < count; i++) if (!Own(hits[i].collider)) return false;
        return true;
    }
    bool Ray(Vector3 origin, Vector3 direction, float length, out RaycastHit closest)
    {
        closest = default;
        int count = Physics.RaycastNonAlloc(origin, direction, hits, length, CollisionMask, QueryTriggerInteraction.Ignore);
        if (count == hits.Length) return false;
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
            if (!Own(hits[i].collider) && hits[i].distance < nearest) { nearest = hits[i].distance; closest = hits[i]; }
        return nearest < float.PositiveInfinity;
    }
    bool Support(Vector3 point, float radius)
    {
        Vector3 right = Vector3.Cross(Vector3.up, inward);
        foreach (Vector3 offset in new[] { inward * radius, -inward * radius, right * radius, -right * radius })
            if (!Ray(point + offset + Vector3.up * 0.1f, Vector3.down, 0.15f, out RaycastHit hit)
                || hit.normal.y < 0.95f || Mathf.Abs(hit.point.y - point.y) > 0.03f) return false;
        return true;
    }
}
