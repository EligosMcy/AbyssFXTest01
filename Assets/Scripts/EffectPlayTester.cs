using Spine;
using Spine.Unity;
using UnityEngine;

/// <summary>
/// 特效播放测试:按 I 生成并播放 Cast 特效,按 O 生成并播放 Hit 特效。
/// 把本脚本挂到场景中任意空物体上,在 Inspector 中拖入两个特效预制体即可。
/// 把本脚本挂到 SkeletonAnimation 所在物体上,可在 Inspector 下拉选择 Cast 同步播放的 Spine 动画。
/// </summary>
public class EffectPlayTester : MonoBehaviour
{
    [Header("HeroSpine")]
    [Tooltip("留空则自动获取本物体上的 SkeletonAnimation")]
    [SerializeField] private SkeletonAnimation _heroAnimation;
    [Tooltip("按 Cast 键时同步播放的 Spine 动画")]
    [SpineAnimation(fallbackToTextField = true)]
    [SerializeField] private string _castSpineAnimation;
    [Tooltip("Spine 动画是否循环播放")]
    [SerializeField] private bool _castSpineLoop;

    [Header("特效预制体")]
    [SerializeField] private GameObject castEffect;
    [SerializeField] private GameObject hitEffect;

    [Header("按键")]
    [SerializeField] private KeyCode castKey = KeyCode.I;
    [SerializeField] private KeyCode hitKey = KeyCode.O;

    [Header("生成位置")]
    [Tooltip("Cast 特效生成点,留空则使用挂载本脚本的物体位置")]
    [SerializeField] private Transform castSpawnPoint;
    [Tooltip("Hit 特效生成点,留空则使用挂载本脚本的物体位置")]
    [SerializeField] private Transform hitSpawnPoint;

    [Header("实例缩放(localScale 绝对值)")]
    [Tooltip("Cast 生成实例的 localScale。注意 Cast 预制体根节点自带 5 倍缩放,填 1 会缩回原始大小的 1/5")]
    [SerializeField] private Vector3 castScale = Vector3.one;
    [Tooltip("Hit 生成实例的 localScale")]
    [SerializeField] private Vector3 hitScale = Vector3.one;

    [Header("自动销毁")]
    [SerializeField] private bool autoDestroy = true;
    [Tooltip("特效生成后多久销毁(秒)")]
    [SerializeField] private float destroyDelay = 5f;

    private void Update()
    {
        if (Input.GetKeyDown(castKey))
        {
            PlayCastSpineAnimation();
            Spawn(castEffect, "Cast", castSpawnPoint, castScale);
        }

        if (Input.GetKeyDown(hitKey))
        {
            Spawn(hitEffect, "Hit", hitSpawnPoint, hitScale);
        }
    }

    private void PlayCastSpineAnimation()
    {
        SkeletonAnimation heroAnimation = _heroAnimation != null ? _heroAnimation : GetComponent<SkeletonAnimation>();
        if (heroAnimation == null || string.IsNullOrEmpty(_castSpineAnimation))
        {
            return;
        }

        var state = heroAnimation.AnimationState;
        state.ClearTracks();
        state.SetAnimation(0, _castSpineAnimation, _castSpineLoop);
    }

    private void Spawn(GameObject prefab, string effectName, Transform spawnPoint, Vector3 scale)
    {
        if (prefab == null)
        {
            Debug.LogWarning($"[EffectPlayTester] 未指定 {effectName} 特效预制体,请在 Inspector 中拖入。");
            return;
        }

        Transform origin = spawnPoint != null ? spawnPoint : transform;
        GameObject instance = Instantiate(prefab, origin.position, origin.rotation);

        // 直接设置实例的 localScale(Cast 预制体根节点自带 5 倍缩放,这里会覆盖掉)
        instance.transform.localScale = scale;

        PlayEffects(instance, effectName);

        if (autoDestroy)
        {
            Destroy(instance, destroyDelay);
        }
    }

    private static void PlayEffects(GameObject instance, string effectName)
    {
        int animatorCount = 0;
        int particleCount = 0;

        // 播放 Animator 动画(默认状态)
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

        // 播放所有粒子系统(含子物体),先 Clear 保证每次生成都从头播放
        foreach (ParticleSystem particle in instance.GetComponentsInChildren<ParticleSystem>(true))
        {
            particle.Clear(true);
            particle.Play(true);
            particleCount++;
        }

        Debug.Log($"[EffectPlayTester] {effectName} 已生成:动画 {animatorCount} 个,粒子系统 {particleCount} 个");
    }
}
