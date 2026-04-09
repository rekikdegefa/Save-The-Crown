using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Simple room camera: SmoothDamp toward <see cref="currentPosX"/> on X. Doors call <see cref="MoveToNewRoom"/>.
/// Optional follow player + look-ahead. Optional merged <b>Wall Left</b> + <b>Sky</b> bounds to limit look-ahead and keep the camera view inside the level frame.
/// </summary>
[RequireComponent(typeof(Camera))]
public class CameraController : MonoBehaviour
{
    [Header("Room camera")]
    [SerializeField] private float speed = 0.15f;
    private float currentPosX;
    private Vector3 velocity = Vector3.zero;

    [Header("Follow player")]
    [SerializeField] private bool followPlayer = true;
    [SerializeField] private Transform player;
    [SerializeField] private float aheadDistance = 2f;
    [SerializeField] private float cameraSpeed = 3f;
    private float lookAhead;

    [Header("Wall & sky bounds")]
    [Tooltip("Use merged Wall Left + Sky bounds for look-ahead limits and for keeping the camera view inside that frame (X and Y).")]
    [SerializeField] private bool limitByWallAndSky = true;
    [Tooltip("Assign the Wall Left object (uses SpriteRenderer / Collider2D bounds from it and its children).")]
    [SerializeField] private Transform wallLeftLimit;
    [Tooltip("Assign the Sky background object (same bounds rules). Merged with Wall Left for min/max camera X/Y.")]
    [SerializeField] private Transform skyBackgroundLimit;

    private Camera _cam;

    [Header("Rendering (fix trails / afterimages)")]
    [Tooltip("Forces the camera to clear every frame to avoid 'ghosting'/trails that look like duplicated sprites.")]
    [SerializeField] private bool forceClearEachFrame = true;
    [Tooltip("Background color used when Force Clear Each Frame is enabled. Alpha should typically be 1.")]
    [SerializeField] private Color forcedBackgroundColor = new Color(0f, 0f, 0f, 1f);

    private void Awake()
    {
        _cam = GetComponent<Camera>();
        ApplyForcedClearSettings();
        currentPosX = transform.position.x;
        ResolvePlayer();
    }

    private void OnEnable()
    {
        ResolvePlayer();
        ApplyForcedClearSettings();
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
    }

    private void ApplyForcedClearSettings()
    {
        if (!forceClearEachFrame || _cam == null)
            return;

        _cam.clearFlags = CameraClearFlags.SolidColor;
        // Ensure opaque background so previous frame doesn't show through.
        forcedBackgroundColor.a = 1f;
        _cam.backgroundColor = forcedBackgroundColor;
    }

    private void OnPreRender()
    {
        // Some render setups (URP camera stacking / overlay cameras / custom renderer features)
        // can still produce trails even when clear flags are set. Explicitly clearing here
        // prevents "afterimage" accumulation that looks like duplicated sprites.
        if (!forceClearEachFrame)
            return;
        forcedBackgroundColor.a = 1f;
        GL.Clear(true, true, forcedBackgroundColor);
    }

    private void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam)
    {
        // SRP/URP-safe clear path. OnPreRender/GL.Clear may not run in SRP in the way you'd expect.
        if (!forceClearEachFrame || _cam == null || cam != _cam)
            return;

        forcedBackgroundColor.a = 1f;
        CommandBuffer cmd = CommandBufferPool.Get("ForceClearCamera");
        cmd.ClearRenderTarget(true, true, forcedBackgroundColor);
        context.ExecuteCommandBuffer(cmd);
        CommandBufferPool.Release(cmd);
    }

    private void ResolvePlayer()
    {
        if (player != null)
            return;

        GameObject go = GameObject.FindGameObjectWithTag("Player");
        if (go != null)
            player = go.transform;
    }

    private void LateUpdate()
    {
        ResolvePlayer();

        float targetX = currentPosX;

        if (followPlayer && player != null)
        {
            lookAhead = Mathf.Lerp(lookAhead, aheadDistance * player.localScale.x, Time.deltaTime * cameraSpeed);
            ClampLookAheadAgainstWallAndSky();
            targetX = player.position.x + lookAhead;
        }

        Vector3 next = Vector3.SmoothDamp(
            transform.position,
            new Vector3(targetX, transform.position.y, transform.position.z),
            ref velocity,
            speed);

        ClampPositionToWallAndSkyViewport(ref next);
        transform.position = next;
    }

    private void ClampLookAheadAgainstWallAndSky()
    {
        if (!limitByWallAndSky || player == null || _cam == null || !_cam.orthographic)
            return;
        if (!TryGetMergedWallAndSkyCameraXRange(out float minCamX, out float maxCamX))
            return;

        float px = player.position.x;
        float minLh = minCamX - px;
        float maxLh = maxCamX - px;
        lookAhead = Mathf.Clamp(lookAhead, minLh, maxLh);
        lookAhead = Mathf.Clamp(lookAhead, -aheadDistance, aheadDistance);
    }

    private void ClampPositionToWallAndSkyViewport(ref Vector3 pos)
    {
        if (!limitByWallAndSky || _cam == null || !_cam.orthographic)
            return;
        if (!TryGetMergedWallAndSkyCameraXYRanges(out float minX, out float maxX, out float minY, out float maxY))
            return;

        if (minX <= maxX)
            pos.x = Mathf.Clamp(pos.x, minX, maxX);
        if (minY <= maxY)
            pos.y = Mathf.Clamp(pos.y, minY, maxY);
    }

    private bool TryGetMergedWallAndSkyWorldBounds(out Bounds world)
    {
        world = default;
        if (wallLeftLimit == null && skyBackgroundLimit == null)
            return false;
        return TryMergeWorldBounds(wallLeftLimit, skyBackgroundLimit, out world);
    }

    private bool TryGetMergedWallAndSkyCameraXRange(out float minCamX, out float maxCamX)
    {
        minCamX = maxCamX = 0f;
        if (_cam == null || !_cam.orthographic || !TryGetMergedWallAndSkyWorldBounds(out Bounds world))
            return false;

        float halfW = _cam.orthographicSize * _cam.aspect;
        minCamX = world.min.x + halfW;
        maxCamX = world.max.x - halfW;
        if (minCamX > maxCamX)
            return false;
        return true;
    }

    private bool TryGetMergedWallAndSkyCameraXYRanges(out float minX, out float maxX, out float minY, out float maxY)
    {
        minX = maxX = minY = maxY = 0f;
        if (_cam == null || !_cam.orthographic || !TryGetMergedWallAndSkyWorldBounds(out Bounds world))
            return false;

        float halfH = _cam.orthographicSize;
        float halfW = halfH * _cam.aspect;
        minX = world.min.x + halfW;
        maxX = world.max.x - halfW;
        minY = world.min.y + halfH;
        maxY = world.max.y - halfH;
        return true;
    }

    private static bool TryMergeWorldBounds(Transform a, Transform b, out Bounds merged)
    {
        merged = default;
        bool has = false;
        if (a != null)
        {
            Bounds ba = EncapsulateHierarchyWorldBounds(a);
            merged = ba;
            has = true;
        }

        if (b != null)
        {
            Bounds bb = EncapsulateHierarchyWorldBounds(b);
            if (!has)
            {
                merged = bb;
                has = true;
            }
            else
                merged.Encapsulate(bb);
        }

        return has;
    }

    private static Bounds EncapsulateHierarchyWorldBounds(Transform root)
    {
        bool has = false;
        Bounds b = default;
        foreach (SpriteRenderer sr in root.GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (!sr.enabled)
                continue;
            if (!has)
            {
                b = sr.bounds;
                has = true;
            }
            else
                b.Encapsulate(sr.bounds);
        }

        foreach (Collider2D c in root.GetComponentsInChildren<Collider2D>(true))
        {
            if (!c.enabled)
                continue;
            if (!has)
            {
                b = c.bounds;
                has = true;
            }
            else
                b.Encapsulate(c.bounds);
        }

        if (!has)
            b = new Bounds(root.position, Vector3.zero);
        return b;
    }

    public void MoveToNewRoom(Transform newRoom)
    {
        if (newRoom == null)
            return;

        currentPosX = newRoom.position.x;
    }
}
