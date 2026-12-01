using Spine;
using Spine.Unity;
using UnityEngine;

/// <summary>
/// 特效播放测试。
/// 按 U：播放 AttackAll，生成拖尾；VFX_ReleaseStart 生成蓄力 + 尖刺；VFX_ReleaseEnd 生成闪光。
/// 按 I：播放 Cast 动画并生成整体 Cast 特效。
/// 按 O：生成 Hit 特效。
/// 按 P：播放指定 Spine 动画，监听该动画的 Trigger 事件，事件触发时生成 Hit 特效。
/// 把本脚本挂到场景中任意空物体上，在 Inspector 中拖入特效预制体即可。
/// 把本脚本挂到 SkeletonAnimation 所在物体上，可在 Inspector 下拉选择 Spine 动画与事件。
/// </summary>
public class EffectPlayTester : MonoBehaviour
{
    private enum UCastState
    {
        Idle,
        Windup,
        Releasing,
        Finishing
    }

    [Header("HeroSpine")]
    [Tooltip("留空则自动获取本物体上的 SkeletonAnimation")]
    [SerializeField] private SkeletonAnimation _heroAnimation;

    [Tooltip("I 键播放的 Cast 动画；U 键事件驱动施法也使用这个动画，请确保它带有 VFX_ReleaseStart/VFX_ReleaseEnd 事件")]
    [SpineAnimation(fallbackToTextField = true)]
    [SerializeField] private string _castSpineAnimation;

    [Tooltip("I 键的 Cast 动画是否循环播放；U 键始终不循环")]
    [SerializeField] private bool _castSpineLoop;

    [Header("U 键：事件驱动 Cast")]
    [Tooltip("按下 U 时生成的拖尾特效")]
    [SerializeField] private GameObject trailEffect;

    [Tooltip("VFX_ReleaseStart 时生成的蓄力特效")]
    [SerializeField] private GameObject chargeEffect;

    [Tooltip("VFX_ReleaseEnd 时生成的闪光特效")]
    [SerializeField] private GameObject flashEffect;

    [Tooltip("Spine 事件名：真正开始释放")]
    [SpineEvent(fallbackToTextField = true)]
    [SerializeField] private string _releaseStartEventName = "VFX_ReleaseStart";

    [Tooltip("Spine 事件名：释放完毕")]
    [SpineEvent(fallbackToTextField = true)]
    [SerializeField] private string _releaseEndEventName = "VFX_ReleaseEnd";

    [SerializeField] private KeyCode uCastKey = KeyCode.U;

    [Header("P 键：播放 Spine 动画并在 Trigger 事件时生成 Hit")]
    [Tooltip("按 P 键播放的 Spine 动画（请选择带 Trigger 事件的动画，例如 AttackSP）")]
    [SpineAnimation(fallbackToTextField = true)]
    [SerializeField] private string _hitSpineAnimation;

    [Tooltip("监听的 Spine 事件名")]
    [SpineEvent(fallbackToTextField = true)]
    [SerializeField] private string _triggerEventName = "Trigger";

    [Tooltip("触发 Hit 特效的按键")]
    [SerializeField] private KeyCode hitTriggerKey = KeyCode.P;

    [Header("特效预制体")]
    [Tooltip("I 键测试用的整体 Cast 特效")]
    [SerializeField] private GameObject castEffect;

    [Tooltip("O/P 的 Hit 特效；U 的 VFX_ReleaseStart 也用它作为尖刺")]
    [SerializeField] private GameObject hitEffect;

    [Header("按键")]
    [SerializeField] private KeyCode castKey = KeyCode.I;
    [SerializeField] private KeyCode hitKey = KeyCode.O;

    [Header("生成位置")]
    [Tooltip("U 的拖尾/蓄力/闪光，以及 I 的 Cast 特效生成点；预制体内部已有偏移")]
    [SerializeField] private Transform castSpawnPoint;

    [Tooltip("O/P 的 Hit 特效生成点；U 的尖刺也使用这个点")]
    [SerializeField] private Transform hitSpawnPoint;

    [Header("实例缩放（localScale 绝对值）")]
    [Tooltip("Cast 生成实例的 localScale。注意 Cast 预制体根节点自带 5 倍缩放，填 1 会缩回原始大小的 1/5")]
    [SerializeField] private Vector3 castScale = Vector3.one;

    [Tooltip("Hit 生成实例的 localScale")]
    [SerializeField] private Vector3 hitScale = Vector3.one;

    [Header("自动销毁")]
    [SerializeField] private bool autoDestroy = true;

    [Tooltip("特效生成后多久销毁（秒）")]
    [SerializeField] private float destroyDelay = 5f;

    private UCastState _uCastState;
    private TrackEntry _currentCastTrack;
    private GameObject _uTrailInstance;
    private GameObject _uChargeInstance;
    private bool _castEventsSubscribed;

    private void OnEnable()
    {
        SubscribeCastEvents();
    }

    private void Start()
    {
        SubscribeCastEvents();
    }

    private void OnDisable()
    {
        SkeletonAnimation heroAnimation = GetHeroAnimation();
        if (heroAnimation != null && heroAnimation.AnimationState != null)
        {
            heroAnimation.AnimationState.Event -= OnCastAnimationEvent;
            heroAnimation.AnimationState.Event -= OnHitAnimationEvent;
        }

        _castEventsSubscribed = false;

        if (_uCastState != UCastState.Idle)
        {
            InterruptUCast();
        }
        else
        {
            DestroyInstance(ref _uTrailInstance);
            DestroyInstance(ref _uChargeInstance);
        }
    }

    private void SubscribeCastEvents()
    {
        if (_castEventsSubscribed)
        {
            return;
        }

        SkeletonAnimation heroAnimation = GetHeroAnimation();
        if (heroAnimation == null || heroAnimation.AnimationState == null)
        {
            return;
        }

        heroAnimation.AnimationState.Event += OnCastAnimationEvent;
        _castEventsSubscribed = true;
    }

    private void Update()
    {
        if (Input.GetKeyDown(uCastKey))
        {
            TryStartUCast();
        }

        UpdateUCastState();

        if (Input.GetKeyDown(castKey))
        {
            if (_uCastState != UCastState.Idle)
            {
                InterruptUCast();
            }

            PlayCastSpineAnimation(_castSpineLoop);
            Spawn(castEffect, "Cast", castSpawnPoint, castScale);
        }

        if (Input.GetKeyDown(hitKey))
        {
            Spawn(hitEffect, "Hit", hitSpawnPoint, hitScale);
        }

        if (Input.GetKeyDown(hitTriggerKey))
        {
            PlayHitAnimationAndWaitTrigger();
        }
    }

    private SkeletonAnimation GetHeroAnimation()
    {
        return _heroAnimation != null ? _heroAnimation : GetComponent<SkeletonAnimation>();
    }

    private TrackEntry PlayCastSpineAnimation(bool loop)
    {
        SkeletonAnimation heroAnimation = GetHeroAnimation();
        if (heroAnimation == null || heroAnimation.AnimationState == null || string.IsNullOrEmpty(_castSpineAnimation))
        {
            return null;
        }

        var state = heroAnimation.AnimationState;
        state.ClearTracks();
        return state.SetAnimation(0, _castSpineAnimation, loop);
    }

    private void TryStartUCast()
    {
        SubscribeCastEvents();

        // ReleaseStart 之前不可打断
        if (_uCastState == UCastState.Windup)
        {
            return;
        }

        if (_uCastState != UCastState.Idle)
        {
            InterruptUCast();
        }

        BeginUCast();
    }

    private void BeginUCast()
    {
        SkeletonAnimation heroAnimation = GetHeroAnimation();
        if (heroAnimation == null || heroAnimation.AnimationState == null)
        {
            Debug.LogWarning("[EffectPlayTester] 未配置 SkeletonAnimation，无法执行 U 施法。");
            return;
        }

        // U 施法使用 AttackAll 的新事件；先移除旧 P 键的 Trigger 监听，避免 0.833s 重复生成 Hit
        heroAnimation.AnimationState.Event -= OnHitAnimationEvent;

        TrackEntry track = PlayCastSpineAnimation(false);
        if (track == null)
        {
            Debug.LogWarning("[EffectPlayTester] 未配置 Cast 动画，无法执行 U 施法。");
            return;
        }

        _currentCastTrack = track;
        _uCastState = UCastState.Windup;

        _uTrailInstance = Spawn(trailEffect, "Trail", castSpawnPoint, castScale, true);
    }

    private void OnCastAnimationEvent(TrackEntry trackEntry, Spine.Event spineEvent)
    {
        if (trackEntry != _currentCastTrack)
        {
            return;
        }

        if (spineEvent.Data.Name == _releaseStartEventName)
        {
            if (_uCastState != UCastState.Windup)
            {
                return;
            }

            _uCastState = UCastState.Releasing;
            _uChargeInstance = Spawn(chargeEffect, "Charge", castSpawnPoint, castScale, false);
            Spawn(hitEffect, "Spike", hitSpawnPoint, hitScale, false);
        }
        else if (spineEvent.Data.Name == _releaseEndEventName)
        {
            if (_uCastState != UCastState.Releasing)
            {
                return;
            }

            _uCastState = UCastState.Finishing;
            Spawn(flashEffect, "Flash", castSpawnPoint, castScale, false);
        }
    }

    private void UpdateUCastState()
    {
        if (_uCastState == UCastState.Idle)
        {
            return;
        }

        SkeletonAnimation heroAnimation = GetHeroAnimation();
        if (heroAnimation == null || heroAnimation.AnimationState == null)
        {
            EndUCast(true);
            return;
        }

        TrackEntry track = heroAnimation.AnimationState.GetTrack(0);
        if (track == null || track != _currentCastTrack)
        {
            // 被外部动画替换（例如旧 I/P 测试）
            EndUCast(true);
        }
        else if (track.IsComplete)
        {
            // 正常播放结束，保留已经生成的蓄力光晕/闪光，让自动销毁处理
            EndUCast(false);
        }
    }

    private void EndUCast(bool destroyCastVisuals)
    {
        if (destroyCastVisuals)
        {
            DestroyInstance(ref _uTrailInstance);
            DestroyInstance(ref _uChargeInstance);
        }
        else
        {
            _uTrailInstance = null;
            _uChargeInstance = null;
        }

        _currentCastTrack = null;
        _uCastState = UCastState.Idle;
    }

    private void InterruptUCast()
    {
        SkeletonAnimation heroAnimation = GetHeroAnimation();
        if (heroAnimation != null && heroAnimation.AnimationState != null)
        {
            heroAnimation.AnimationState.ClearTracks();
            heroAnimation.AnimationState.Event -= OnHitAnimationEvent;
        }

        _currentCastTrack = null;
        _uCastState = UCastState.Idle;
        DestroyInstance(ref _uTrailInstance);
        DestroyInstance(ref _uChargeInstance);
    }

    private void PlayHitAnimationAndWaitTrigger()
    {
        // U 施法进行中时忽略 P，避免旧测试打断新的 U 流程
        if (_uCastState != UCastState.Idle)
        {
            Debug.LogWarning("[EffectPlayTester] U 施法进行中，忽略 P 键 Hit 测试。");
            return;
        }

        SkeletonAnimation heroAnimation = GetHeroAnimation();
        if (heroAnimation == null || string.IsNullOrEmpty(_hitSpineAnimation))
        {
            Debug.LogWarning("[EffectPlayTester] 未配置 Hit 动画或 SkeletonAnimation。");
            return;
        }

        var state = heroAnimation.AnimationState;

        // 避免重复按键时重复订阅
        state.Event -= OnHitAnimationEvent;
        state.Event += OnHitAnimationEvent;

        state.ClearTracks();
        state.SetAnimation(0, _hitSpineAnimation, false);
        Spawn(castEffect, "Cast", castSpawnPoint, castScale);
    }

    private void OnHitAnimationEvent(TrackEntry trackEntry, Spine.Event spineEvent)
    {
        // 只监听按键播放的那条动画在 0 号轨道上的 Trigger 事件
        if (trackEntry.TrackIndex != 0) return;
        if (trackEntry.Animation == null || trackEntry.Animation.Name != _hitSpineAnimation) return;
        if (spineEvent.Data.Name != _triggerEventName) return;

        SkeletonAnimation heroAnimation = GetHeroAnimation();
        if (heroAnimation != null)
        {
            heroAnimation.AnimationState.Event -= OnHitAnimationEvent;
        }

        Spawn(hitEffect, "Hit", hitSpawnPoint, hitScale);
    }

    private GameObject Spawn(GameObject prefab, string effectName, Transform spawnPoint, Vector3 scale, bool playAnimator = true)
    {
        if (prefab == null)
        {
            Debug.LogWarning($"[EffectPlayTester] 未指定 {effectName} 特效预制体，请在 Inspector 中拖入。");
            return null;
        }

        Transform origin = spawnPoint != null ? spawnPoint : transform;
        GameObject instance = Instantiate(prefab, origin.position, origin.rotation);

        instance.transform.localScale = scale;

        PlayEffects(instance, effectName, playAnimator);

        if (autoDestroy)
        {
            Destroy(instance, destroyDelay);
        }

        return instance;
    }

    private static void PlayEffects(GameObject instance, string effectName, bool playAnimator)
    {
        int animatorCount = 0;
        int particleCount = 0;

        // 只有拖尾预制体需要播放 Animator；蓄力/闪光/尖刺只播放粒子
        if (playAnimator)
        {
            foreach (Animator animator in instance.GetComponentsInChildren<Animator>(true))
            {
                if (animator.runtimeAnimatorController == null)
                {
                    continue;
                }

                animator.Rebind();
                animator.Update(0f);
                animator.Play(0, 0, 0f);
                animatorCount++;
            }
        }
        else
        {
            // 拆出来的蓄力/闪光预制体可能仍带着复制过来的 Animator，禁用掉避免它自动播放
            foreach (Animator animator in instance.GetComponentsInChildren<Animator>(true))
            {
                animator.enabled = false;
            }
        }

        // 播放所有粒子系统（含子物体），先 Clear 保证每次生成都从头播放
        foreach (ParticleSystem particle in instance.GetComponentsInChildren<ParticleSystem>(true))
        {
            particle.Clear(true);
            particle.Play(true);
            particleCount++;
        }

        // 拖尾从新位置开始，清掉实例化前的残留点
        foreach (TrailRenderer trail in instance.GetComponentsInChildren<TrailRenderer>(true))
        {
            trail.Clear();
            trail.emitting = true;
        }

        Debug.Log($"[EffectPlayTester] {effectName} 已生成：动画 {animatorCount} 个，粒子系统 {particleCount} 个");
    }

    private static void DestroyInstance(ref GameObject instance)
    {
        if (instance != null)
        {
            UnityEngine.Object.Destroy(instance);
        }

        instance = null;
    }
}
