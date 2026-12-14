using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Считает детализацию около активной камеры SDK и тел локальных игроков.
/// </summary>
/// <remarks>
/// Ближний уровень считается по текущим позициям. Видимость дальних сфер берётся из
/// <see cref="CullingGroup"/> активной камеры; если камера SDK неактивна, используется <see cref="Camera.main"/>.
/// Без камеры или при выключенном LOD сущности остаются на полном уровне.
/// </remarks>
public class EntityLodService : PRMonoBehaviourSingletonBase<EntityLodService>
{
    private readonly List<EntityLod> members = new();

    private readonly List<Vector3> localViewOrigins = new(2);

    private BoundingSphere[] spheres = new BoundingSphere[64];

    private CullingGroup group;

    private Camera viewer;

    /// <summary>
    /// Сдвиг за кадр, после которого видимость по прошлой отрисовке не в счёт: телепорт, респаун, прыжок камеры.
    /// Обычный бег — доли метра за кадр.
    /// </summary>
    private const float JumpDistance = 4f;

    private Vector3 lastCameraPosition;

    private bool hasLastCamera;

    /// <summary>
    /// Сколько сущностей под детализацией.
    /// </summary>
    public int Count => members.Count;

    internal void Register(EntityLod lod)
    {
        if (lod == null || lod.ServiceIndex >= 0)
            return;

        lod.ServiceIndex = members.Count;
        lod.SettleFrame = Time.frameCount + 1;
        members.Add(lod);

        if (spheres.Length < members.Count)
        {
            System.Array.Resize(ref spheres, spheres.Length * 2);
            group?.SetBoundingSpheres(spheres);
        }

        spheres[lod.ServiceIndex] = lod.WorldSphere;
        group?.SetBoundingSphereCount(members.Count);
    }

    internal void Unregister(EntityLod lod)
    {
        int index = lod != null ? lod.ServiceIndex : -1;

        if (index < 0 || index >= members.Count || members[index] != lod)
            return;

        // На место ушедшего — последний: список без дыр, как и массив сфер у CullingGroup.
        int last = members.Count - 1;

        if (index != last)
        {
            EntityLod moved = members[last];
            members[index] = moved;
            spheres[index] = spheres[last];
            moved.ServiceIndex = index;
            moved.SettleFrame = Time.frameCount + 1;
            moved.HasLastCenter = false;
        }

        members.RemoveAt(last);
        lod.ServiceIndex = -1;
        group?.SetBoundingSphereCount(members.Count);
    }

    protected override void PRUpdate()
    {
        base.PRUpdate();

        EntityLodSettings settings = PRUnitySDK.Settings != null ? PRUnitySDK.Settings.EntityLod : null;
        Camera camera = settings == null || settings.Enabled ? SelectViewingCamera() : null;

        if (camera == null)
        {
            SetAllFull();
            // Включат снова — камера привяжется заново, и прошлые ответы CullingGroup не будут приняты за новые.
            viewer = null;
            hasLastCamera = false;
            return;
        }

        Evaluate(camera, settings != null ? settings.NearDistance : 15f);
    }

    private static Camera SelectViewingCamera()
    {
        Camera current = CameraTracker.TryGetInstance(out CameraTracker tracker) ? tracker.Current : null;
        return current != null && current.isActiveAndEnabled ? current : Camera.main;
    }

    // Evaluated separately from PRUpdate so tests can supply a camera and near distance.
    internal void Evaluate(Camera camera, float nearDistance)
    {
        localViewOrigins.Clear();
        if (PlayerService.TryGetInstance(out PlayerTracker players))
            players.CollectLocalViewPositions(localViewOrigins);

        EvaluateFrom(camera, nearDistance, localViewOrigins);
    }

    internal void EvaluateFrom(Camera camera, float nearDistance, IReadOnlyList<Vector3> playerOrigins)
    {
        SetupGroup(camera);

        int frame = Time.frameCount;

        // Камера прыгнула (респаун, смена вида): прошлая отрисовка видела другое — кадр всем полной детализации.
        Vector3 cameraPosition = camera.transform.position;
        if (hasLastCamera && (cameraPosition - lastCameraPosition).sqrMagnitude > JumpDistance * JumpDistance)
        {
            foreach (EntityLod member in members)
                member.SettleFrame = frame + 1;
        }

        lastCameraPosition = cameraPosition;
        hasLastCamera = true;

        for (int index = members.Count - 1; index >= 0; index--)
        {
            // Слушатель мог выключить сущность, и список сдвинулся.
            if (index >= members.Count)
                continue;

            EntityLod lod = members[index];
            BoundingSphere sphere = lod.WorldSphere;
            spheres[index] = sphere;

            // CullingGroup отвечает по прошлой отрисовке: сущность, прыгнувшая за кадр, могла уйти в кадр из-за спины.
            if (lod.HasLastCenter && (sphere.position - lod.LastCenter).sqrMagnitude > JumpDistance * JumpDistance)
                lod.SettleFrame = frame + 1;
            lod.LastCenter = sphere.position;
            lod.HasLastCenter = true;

            // Пока данных о новом месте нет — полная детализация: лишняя тень на кадр незаметна, замершая поза — заметна.
            if (frame < lod.SettleFrame)
            {
                lod.SetLevel(EntityLodLevel.Full);
                continue;
            }

            // CullingGroup visibility comes from the last cull. Use current positions for the near tier,
            // so a nearby moving bot is not throttled because of an old frame or a backed-off camera.
            EntityLodLevel level = IsNear(sphere, cameraPosition, nearDistance, playerOrigins)
                ? EntityLodLevel.Full
                : group.IsVisible(index) ? EntityLodLevel.Reduced : EntityLodLevel.Hidden;

            lod.SetLevel(level);
        }
    }

    private static bool IsNear(BoundingSphere sphere, Vector3 cameraPosition, float nearDistance,
        IReadOnlyList<Vector3> playerOrigins)
    {
        if (nearDistance <= 0f)
            return false;

        float distance = nearDistance + sphere.radius;
        float limit = distance * distance;
        if ((sphere.position - cameraPosition).sqrMagnitude <= limit)
            return true;

        for (int i = 0; i < playerOrigins.Count; i++)
            if ((sphere.position - playerOrigins[i]).sqrMagnitude <= limit)
                return true;

        return false;
    }

    protected override void UnRegisterEventsOnDestroy()
    {
        group?.Dispose();
        group = null;
        base.UnRegisterEventsOnDestroy();
    }

    private void SetupGroup(Camera camera)
    {
        if (group == null)
        {
            group = new CullingGroup();
            group.SetBoundingSpheres(spheres);
            group.SetBoundingSphereCount(members.Count);
        }

        if (viewer != camera)
        {
            viewer = camera;
            group.targetCamera = camera;

            // Сменилась камера — прежние ответы о видимости не про неё.
            int settle = Time.frameCount + 1;
            foreach (EntityLod lod in members)
                lod.SettleFrame = settle;
        }
    }

    private void SetAllFull()
    {
        for (int index = members.Count - 1; index >= 0; index--)
        {
            if (index < members.Count)
                members[index].SetLevel(EntityLodLevel.Full);
        }
    }
}
