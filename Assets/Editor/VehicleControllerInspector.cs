using UnityEditor;

// A profile is the default on configured cars. Unassigned prototypes can still
// be tuned in place. In Play Mode show the runtime copy for debugging.
[CustomEditor(typeof(VehicleController))]
public sealed class VehicleControllerInspector : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        DrawPropertiesExcluding(serializedObject, "m_Script", "tuning");
        var profile = serializedObject.FindProperty("profile");
        if (!profile.objectReferenceValue || EditorApplication.isPlaying)
            EditorGUILayout.PropertyField(serializedObject.FindProperty("tuning"), true);
        else
            EditorGUILayout.HelpBox("Edit the assigned profile for startup values. In-game changes affect only this vehicle.", MessageType.Info);
        serializedObject.ApplyModifiedProperties();
    }
}
