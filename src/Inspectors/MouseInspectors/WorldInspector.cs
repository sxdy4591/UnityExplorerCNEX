// Modified by UnityExplorerCNEX from upstream (UnityExplorer 4.13.6 / UniverseLib pin 0a84d9e)
// on 2026-12-16: Chinese localization hooks/font integration. See CHANGES.md.

using System.Diagnostics.CodeAnalysis;

#nullable enable

namespace UnityExplorer.Inspectors.MouseInspectors;

public class WorldInspector : MouseInspectorBase
{
    private static Camera? MainCamera;
    private static GameObject? lastHitObject;

    public override void OnBeginMouseInspect()
    {
        if (!EnsureMainCamera())
        {
            ExplorerCore.LogWarning(UnityExplorer.Cnex.Localization.Loc.T("No valid cameras found! Cannot inspect world!"));
        }
    }


    public override void ClearHitData()
    {
        lastHitObject = null;
    }

    public override void OnSelectMouseInspect()
    {
        InspectorManager.Inspect(lastHitObject);
    }

    public override void UpdateMouseInspect(Vector2 mousePos)
    {
        // Attempt to ensure camera each time UpdateMouseInspect is called
        // in case something changed or wasn't set initially.
        var camera = EnsureMainCamera();
        if (camera == null)
        {
            ExplorerCore.LogWarning(UnityExplorer.Cnex.Localization.Loc.T("No Main Camera was found, unable to inspect world!"));
            MouseInspector.Instance.StopInspect();
            return;
        }

        Ray ray = camera.ScreenPointToRay(mousePos);
        Physics.Raycast(ray, out RaycastHit hit, 1000f);

        if (hit.transform)
        {
            OnHitGameObject(hit.transform.gameObject);
        }
        else if (lastHitObject)
        {
            MouseInspector.Instance.ClearHitData();
        }
    }

    internal void OnHitGameObject(GameObject obj)
    {
        if (obj != lastHitObject)
        {
            lastHitObject = obj;
            MouseInspector.Instance.UpdateObjectNameLabel(UnityExplorer.Cnex.Localization.Loc.F("<b>Click to Inspect:</b> <color=cyan>{0}</color>", obj.name));
            MouseInspector.Instance.UpdateObjectPathLabel(UnityExplorer.Cnex.Localization.Loc.F("Path: {0}", obj.transform.GetTransformPath(true)));
        }
    }

    public override void OnEndInspect()
    {
        // not needed
    }


    private static Camera? EnsureMainCamera()
    {
        if (MainCamera != null)
        {
            return MainCamera;
        }

        if (TryGetValidMainCamera(out var camera))
        {
            MainCamera = camera;
            MouseInspector.Instance.UpdateInspectorTitle(
                UnityExplorer.Cnex.Localization.Loc.F("<b>World Inspector ({0})</b> (press <b>ESC</b> to cancel)", camera.name)
            );
            ExplorerCore.Log(UnityExplorer.Cnex.Localization.Loc.F("Using '{0}'", camera.transform.GetTransformPath(true)));
            return camera;
        }
        return null;
    }

    private static bool TryGetValidMainCamera(
#if NETFRAMEWORK
        out Camera camera)
#else
        [NotNullWhen(true)] out Camera? camera)
#endif
    {
        camera = Camera.main;
        if (camera != null)
        {
            return true;
        }

        ExplorerCore.LogWarning(UnityExplorer.Cnex.Localization.Loc.T("No Camera.main found, trying to find a camera named 'Main Camera' or 'MainCamera'..."));
        camera = Camera.allCameras.FirstOrDefault(
            c => c.name == "Main Camera" || c.name == "MainCamera");
        if (camera != null)
        {
            return true;
        }

        ExplorerCore.LogWarning(UnityExplorer.Cnex.Localization.Loc.T("No camera named 'Main Camera' or 'MainCamera' found, using the first camera created..."));
        camera = Camera.allCameras.FirstOrDefault();
        if (camera != null)
        {
            return true;
        }

        // If we reach here, no cameras were found at all.
        ExplorerCore.LogWarning(UnityExplorer.Cnex.Localization.Loc.T("No valid main cameras found!"));
        return false;
    }
}
