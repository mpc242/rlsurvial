using UnityEngine;

namespace LastSpark.Foundation.Movement
{
    /// <summary>
    /// Builds and maintains the closed <c>48x32</c> world-unit graveyard perimeter using four outer
    /// zero-friction <see cref="BoxCollider2D"/> walls whose inner faces sit strictly at
    /// <c>x = ±24.0</c> and <c>y = ±16.0</c>.
    /// </summary>
    /// <remarks>
    /// Per ADR-0001, <see cref="ArenaBounds"/> attaches zero <see cref="Rigidbody2D"/> components and
    /// zero interior colliders so Box2D contacts occur exclusively between the player and the outer
    /// perimeter walls on the <c>ArenaBounds</c> layer.
    /// </remarks>
    /// <example>
    /// <code>
    /// var arena = new GameObject("ArenaBounds");
    /// var bounds = arena.AddComponent&lt;ArenaBounds&gt;();
    /// bool inside = bounds.ContainsPoint(new Vector2(23.5f, 15.5f), radius: 0.5f);
    /// </code>
    /// </example>
    public sealed class ArenaBounds : MonoBehaviour
    {
        /// <summary>Default arena half-width in world units (<c>48</c> units total width).</summary>
        public const float DefaultHalfWidth = 24f;

        /// <summary>Default arena half-height in world units (<c>32</c> units total height).</summary>
        public const float DefaultHalfHeight = 16f;

        /// <summary>Default thickness of each outer boundary wall collider in world units.</summary>
        public const float DefaultWallThickness = 4f;

        /// <summary>Physics2D layer name assigned to perimeter wall colliders.</summary>
        public const string ArenaBoundsLayerName = "ArenaBounds";

        private const string LeftWallName = "Wall_Left";
        private const string RightWallName = "Wall_Right";
        private const string TopWallName = "Wall_Top";
        private const string BottomWallName = "Wall_Bottom";

        [Header("Arena Dimensions")]
        [SerializeField]
        private float halfWidth = DefaultHalfWidth;

        [SerializeField]
        private float halfHeight = DefaultHalfHeight;

        [SerializeField]
        private float wallThickness = DefaultWallThickness;

        [Header("Physics")]
        [SerializeField]
        private PhysicsMaterial2D zeroFrictionMaterial;

        [SerializeField]
        private BoxCollider2D leftWall;

        [SerializeField]
        private BoxCollider2D rightWall;

        [SerializeField]
        private BoxCollider2D topWall;

        [SerializeField]
        private BoxCollider2D bottomWall;

        private PhysicsMaterial2D ownedRuntimeMaterial;

        /// <summary>Configured half-width of the playable interior in world units (<c>24.0f</c>).</summary>
        public float HalfWidth => halfWidth;

        /// <summary>Configured half-height of the playable interior in world units (<c>16.0f</c>).</summary>
        public float HalfHeight => halfHeight;

        /// <summary>Thickness of the outer <see cref="BoxCollider2D"/> perimeter walls in world units.</summary>
        public float WallThickness => wallThickness;

        /// <summary>Zero-friction, zero-bounciness <see cref="PhysicsMaterial2D"/> applied to all four walls.</summary>
        public PhysicsMaterial2D ZeroFrictionMaterial => zeroFrictionMaterial;

        /// <summary>Left outer perimeter wall collider (inner face at <c>-HalfWidth</c>).</summary>
        public BoxCollider2D LeftWall => leftWall;

        /// <summary>Right outer perimeter wall collider (inner face at <c>+HalfWidth</c>).</summary>
        public BoxCollider2D RightWall => rightWall;

        /// <summary>Top outer perimeter wall collider (inner face at <c>+HalfHeight</c>).</summary>
        public BoxCollider2D TopWall => topWall;

        /// <summary>Bottom outer perimeter wall collider (inner face at <c>-HalfHeight</c>).</summary>
        public BoxCollider2D BottomWall => bottomWall;

        private void Awake()
        {
            ConfigurePerimeter(zeroFrictionMaterial);
        }

        private void OnDestroy()
        {
            if (ownedRuntimeMaterial != null)
            {
                ClearMaterialIfOwned(leftWall, ownedRuntimeMaterial);
                ClearMaterialIfOwned(rightWall, ownedRuntimeMaterial);
                ClearMaterialIfOwned(topWall, ownedRuntimeMaterial);
                ClearMaterialIfOwned(bottomWall, ownedRuntimeMaterial);

                if (ReferenceEquals(zeroFrictionMaterial, ownedRuntimeMaterial))
                {
                    zeroFrictionMaterial = null;
                }

                if (Application.isPlaying)
                {
                    Destroy(ownedRuntimeMaterial);
                }
                else
                {
                    DestroyImmediate(ownedRuntimeMaterial);
                }

                ownedRuntimeMaterial = null;
            }
        }

        /// <summary>
        /// Builds or updates the four outer <see cref="BoxCollider2D"/> perimeter walls centered around
        /// this transform, assigns the <c>ArenaBounds</c> layer, and applies a zero-friction
        /// <see cref="PhysicsMaterial2D"/> (creating an owned runtime fallback if none is supplied).
        /// </summary>
        /// <param name="material">Optional zero-friction material asset to assign to all walls.</param>
        public void ConfigurePerimeter(PhysicsMaterial2D material = null)
        {
            float safeHalfWidth = IsFinitePositive(halfWidth) ? halfWidth : DefaultHalfWidth;
            float safeHalfHeight = IsFinitePositive(halfHeight) ? halfHeight : DefaultHalfHeight;
            float safeThickness = IsFinitePositive(wallThickness) ? wallThickness : DefaultWallThickness;

            halfWidth = safeHalfWidth;
            halfHeight = safeHalfHeight;
            wallThickness = safeThickness;

            PhysicsMaterial2D resolvedMaterial = ResolveMaterial(material);

            int arenaLayer = LayerMask.NameToLayer(ArenaBoundsLayerName);
            if (arenaLayer >= 0)
            {
                gameObject.layer = arenaLayer;
            }

            float verticalWallSpan = (safeHalfHeight + safeThickness) * 2f;
            float horizontalWallSpan = (safeHalfWidth + safeThickness) * 2f;
            float horizontalWallOffsetX = safeHalfWidth + (safeThickness * 0.5f);
            float verticalWallOffsetY = safeHalfHeight + (safeThickness * 0.5f);

            leftWall = EnsureWallCollider(
                leftWall,
                LeftWallName,
                new Vector2(-horizontalWallOffsetX, 0f),
                new Vector2(safeThickness, verticalWallSpan),
                arenaLayer,
                resolvedMaterial);

            rightWall = EnsureWallCollider(
                rightWall,
                RightWallName,
                new Vector2(horizontalWallOffsetX, 0f),
                new Vector2(safeThickness, verticalWallSpan),
                arenaLayer,
                resolvedMaterial);

            topWall = EnsureWallCollider(
                topWall,
                TopWallName,
                new Vector2(0f, verticalWallOffsetY),
                new Vector2(horizontalWallSpan, safeThickness),
                arenaLayer,
                resolvedMaterial);

            bottomWall = EnsureWallCollider(
                bottomWall,
                BottomWallName,
                new Vector2(0f, -verticalWallOffsetY),
                new Vector2(horizontalWallSpan, safeThickness),
                arenaLayer,
                resolvedMaterial);
        }

        /// <summary>
        /// Checks whether <paramref name="worldPoint"/> (inset by <paramref name="radius"/>) lies within
        /// the playable interior bounds of the arena.
        /// </summary>
        /// <param name="worldPoint">World-space position to test.</param>
        /// <param name="radius">Optional entity collider radius inset from the inner wall faces.</param>
        /// <returns><c>true</c> if inside bounds; otherwise <c>false</c>.</returns>
        public bool ContainsPoint(Vector2 worldPoint, float radius = 0f)
        {
            float inset = !float.IsNaN(radius) && !float.IsInfinity(radius) && radius > 0f ? radius : 0f;
            Vector2 center = transform.position;
            float maxX = Mathf.Max(0f, halfWidth - inset);
            float maxY = Mathf.Max(0f, halfHeight - inset);

            return worldPoint.x >= center.x - maxX &&
                   worldPoint.x <= center.x + maxX &&
                   worldPoint.y >= center.y - maxY &&
                   worldPoint.y <= center.y + maxY;
        }

        private PhysicsMaterial2D ResolveMaterial(PhysicsMaterial2D suppliedMaterial)
        {
            if (suppliedMaterial != null)
            {
                if (ownedRuntimeMaterial != null && !ReferenceEquals(ownedRuntimeMaterial, suppliedMaterial))
                {
                    if (Application.isPlaying)
                    {
                        Destroy(ownedRuntimeMaterial);
                    }
                    else
                    {
                        DestroyImmediate(ownedRuntimeMaterial);
                    }

                    ownedRuntimeMaterial = null;
                }

                zeroFrictionMaterial = suppliedMaterial;
                return suppliedMaterial;
            }

            if (zeroFrictionMaterial != null)
            {
                return zeroFrictionMaterial;
            }

            if (ownedRuntimeMaterial == null)
            {
                ownedRuntimeMaterial = new PhysicsMaterial2D("RuntimeArenaZeroFriction2D")
                {
                    friction = 0f,
                    bounciness = 0f,
                    frictionCombine = PhysicsMaterialCombine2D.Minimum,
                    bounceCombine = PhysicsMaterialCombine2D.Minimum
                };
            }

            return ownedRuntimeMaterial;
        }

        private BoxCollider2D EnsureWallCollider(
            BoxCollider2D existing,
            string wallName,
            Vector2 localCenter,
            Vector2 size,
            int arenaLayer,
            PhysicsMaterial2D resolvedMaterial)
        {
            BoxCollider2D wall = existing;
            if (wall == null)
            {
                Transform childTransform = transform.Find(wallName);
                if (childTransform == null)
                {
                    var wallObject = new GameObject(wallName);
                    childTransform = wallObject.transform;
                    childTransform.SetParent(transform, false);
                }

                if (!childTransform.TryGetComponent(out wall))
                {
                    wall = childTransform.gameObject.AddComponent<BoxCollider2D>();
                }
            }

            Transform wallTransform = wall.transform;
            if (wallTransform.parent != transform)
            {
                wallTransform.SetParent(transform, false);
            }

            wallTransform.localPosition = new Vector3(localCenter.x, localCenter.y, 0f);
            wallTransform.localRotation = Quaternion.identity;
            wallTransform.localScale = Vector3.one;

            if (arenaLayer >= 0)
            {
                wall.gameObject.layer = arenaLayer;
            }

            wall.isTrigger = false;
            wall.offset = Vector2.zero;
            wall.size = size;
            wall.sharedMaterial = resolvedMaterial;

            return wall;
        }

        private static void ClearMaterialIfOwned(BoxCollider2D wall, PhysicsMaterial2D owned)
        {
            if (wall != null && ReferenceEquals(wall.sharedMaterial, owned))
            {
                wall.sharedMaterial = null;
            }
        }

        private static bool IsFinitePositive(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value) && value > 0f;
        }
    }
}
