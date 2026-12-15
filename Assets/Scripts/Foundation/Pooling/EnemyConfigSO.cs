using LastSpark.Foundation.Events;
using UnityEngine;

namespace LastSpark.Foundation.Pooling
{
    /// <summary>
    /// Immutable runtime tuning data for an enemy archetype driving the unified <see cref="PooledEnemy"/> prefab.
    /// Fields are serialized private with read-only properties so skipped Domain Reload runs never mutate assets.
    /// </summary>
    /// <example>
    /// <code>
    /// EnemyConfigSO batConfig = EnemyConfigSO.CreateRuntimeInstance(
    ///     EnemyType.Bat, maxHp: 18f, moveSpeed: 4.2f, contactDamage: 10, xpValue: 2, isPriority: false);
    /// </code>
    /// </example>
    [CreateAssetMenu(fileName = "EnemyConfig", menuName = "Last Spark/Pooling/Enemy Config")]
    public sealed class EnemyConfigSO : ScriptableObject
    {
        /// <summary>Default maximum HP used when no config asset is supplied.</summary>
        public const float DefaultMaxHp = 18f;

        /// <summary>Default movement speed in world units/sec.</summary>
        public const float DefaultMoveSpeed = 4.2f;

        /// <summary>Default contact damage dealt to the player.</summary>
        public const int DefaultContactDamage = 10;

        /// <summary>Default XP Soul Gem value dropped on defeat.</summary>
        public const int DefaultXpValue = 2;

        [SerializeField]
        private EnemyType enemyType = EnemyType.Bat;

        [SerializeField, Min(1f)]
        private float maxHp = DefaultMaxHp;

        [SerializeField, Min(0f)]
        private float moveSpeed = DefaultMoveSpeed;

        [SerializeField, Min(0)]
        private int contactDamage = DefaultContactDamage;

        [SerializeField, Min(0)]
        private int xpValue = DefaultXpValue;

        [SerializeField]
        private bool isPriority;

        [SerializeField]
        private Sprite defaultSprite;

        [SerializeField]
        private Material defaultMaterial;

        [SerializeField]
        private Sprite auraSprite;

        [SerializeField]
        private Material auraMaterial;

        /// <summary>Enemy archetype identifier.</summary>
        public EnemyType EnemyType => enemyType;

        /// <summary>Base maximum HP before wave time scaling.</summary>
        public float MaxHp => maxHp;

        /// <summary>Base steering movement speed in units per second.</summary>
        public float MoveSpeed => moveSpeed;

        /// <summary>Base contact damage.</summary>
        public int ContactDamage => contactDamage;

        /// <summary>XP Soul Gem value dropped on combat kill.</summary>
        public int XpValue => xpValue;

        /// <summary>Whether this archetype uses Elite/Boss priority pool slots.</summary>
        public bool IsPriority => isPriority;

        /// <summary>Optional default sprite assigned when acquired.</summary>
        public Sprite DefaultSprite => defaultSprite;

        /// <summary>Optional default SRP-Batcher-compatible sprite material.</summary>
        public Material DefaultMaterial => defaultMaterial;

        /// <summary>Optional foot aura sprite (used for Elite enemies).</summary>
        public Sprite AuraSprite => auraSprite;

        /// <summary>Optional shared material for the foot aura sprite.</summary>
        public Material AuraMaterial => auraMaterial;

        /// <summary>
        /// Creates an in-memory <see cref="EnemyConfigSO"/> instance for headless tests or dynamic setups.
        /// Caller owns the returned asset and should destroy it when finished.
        /// </summary>
        /// <param name="type">Enemy archetype.</param>
        /// <param name="hp">Maximum HP (clamped &gt;= 1).</param>
        /// <param name="speed">Movement speed (clamped &gt;= 0).</param>
        /// <param name="damage">Contact damage (clamped &gt;= 0).</param>
        /// <param name="xp">XP value dropped on kill (clamped &gt;= 0).</param>
        /// <param name="priority">Whether this enemy uses Elite/Boss priority slots.</param>
        /// <param name="sprite">Optional default sprite.</param>
        /// <param name="material">Optional default material.</param>
        /// <returns>A validated in-memory <see cref="EnemyConfigSO"/>.</returns>
        public static EnemyConfigSO CreateRuntimeInstance(
            EnemyType type,
            float hp = DefaultMaxHp,
            float speed = DefaultMoveSpeed,
            int damage = DefaultContactDamage,
            int xp = DefaultXpValue,
            bool priority = false,
            Sprite sprite = null,
            Material material = null,
            Sprite auraSprite = null,
            Material auraMaterial = null)
        {
            EnemyConfigSO instance = CreateInstance<EnemyConfigSO>();
            instance.enemyType = type;
            instance.maxHp = Mathf.Max(1f, hp);
            instance.moveSpeed = Mathf.Max(0f, speed);
            instance.contactDamage = Mathf.Max(0, damage);
            instance.xpValue = Mathf.Max(0, xp);
            instance.isPriority = priority;
            instance.defaultSprite = sprite;
            instance.defaultMaterial = material;
            instance.auraSprite = auraSprite;
            instance.auraMaterial = auraMaterial;
            return instance;
        }

        private void OnValidate()
        {
            maxHp = Mathf.Max(1f, maxHp);
            moveSpeed = Mathf.Max(0f, moveSpeed);
            contactDamage = Mathf.Max(0, contactDamage);
            xpValue = Mathf.Max(0, xpValue);
        }
    }
}
