using UnityEngine;

/// <summary>敌人碰撞体姿态控制器：在站立胶囊、匍匐盒体与死亡禁用三种状态间切换。</summary>
[RequireComponent(typeof(CapsuleCollider))]
[RequireComponent(typeof(BoxCollider))]
public class EnemyColliderController : MonoBehaviour
{
    private static readonly Vector3 STAND_CENTER = new Vector3(0f, 0.9f, 0f);
    private const float STAND_HEIGHT = 1.8f;
    private const float STAND_RADIUS = 0.35f;
    private const int STAND_DIR = 1;
    private static readonly Vector3 CRAWL_CENTER = new Vector3(0f, 0.2f, 0f);
    private static readonly Vector3 CRAWL_SIZE = new Vector3(0.7f, 0.4f, 1.6f);
    private CapsuleCollider capCol;
    private BoxCollider boxCol;
    public enum ColliderState
    {
        Standing,
        Crawl,
        Disabled
    }

    public ColliderState CurrentState { get; private set; } = ColliderState.Standing;

    void Start()
    {
        EnsureColliderCache();
        SetStanding();
    }

    public void SetStanding()
    {
        EnsureColliderCache();
        if (capCol != null)
        {
            capCol.enabled = true;
            capCol.center = STAND_CENTER;
            capCol.height = STAND_HEIGHT;
            capCol.radius = STAND_RADIUS;
            capCol.direction = STAND_DIR;
        }

        if (boxCol != null)
        {
            boxCol.enabled = false;
        }

        CurrentState = ColliderState.Standing;
    }

    public void SetCrawl()
    {
        EnsureColliderCache();
        if (capCol != null)
        {
            capCol.enabled = false;
        }

        if (boxCol != null)
        {
            boxCol.enabled = true;
            boxCol.center = CRAWL_CENTER;
            boxCol.size = CRAWL_SIZE;
        }

        CurrentState = ColliderState.Crawl;
    }

    public void SetDisabled()
    {
        EnsureColliderCache();
        if (capCol != null)
        {
            capCol.enabled = false;
        }

        if (boxCol != null)
        {
            boxCol.enabled = false;
        }

        CurrentState = ColliderState.Disabled;
    }

    public float GetHorizontalReach(Vector3 worldDirection)
    {
        EnsureColliderCache();
        worldDirection.y = 0f;
        if (worldDirection.sqrMagnitude <= 0.0001f)
        {
            return GetMaximumHorizontalReach();
        }

        if (CurrentState == ColliderState.Crawl && boxCol != null)
        {
            Vector3 localDirection = transform.InverseTransformDirection(worldDirection.normalized);
            Vector3 halfSize = boxCol.size * 0.5f;
            return Mathf.Abs(localDirection.x) * halfSize.x + Mathf.Abs(localDirection.z) * halfSize.z;
        }

        if (capCol != null)
        {
            return capCol.radius;
        }
        else
        {
            return STAND_RADIUS;
        }
    }

    public float GetMaximumHorizontalReach()
    {
        EnsureColliderCache();
        if (CurrentState == ColliderState.Crawl && boxCol != null)
        {
            Vector3 halfSize = boxCol.size * 0.5f;
            return Mathf.Max(halfSize.x, halfSize.z);
        }

        if (capCol != null)
        {
            return capCol.radius;
        }
        else
        {
            return STAND_RADIUS;
        }
    }

    private void EnsureColliderCache()
    {
        if (capCol == null)
        {
            capCol = GetComponent<CapsuleCollider>();
        }

        if (boxCol == null)
        {
            boxCol = GetComponent<BoxCollider>();
        }
    }
}
