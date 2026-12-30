using HapticLens;
using UnityEngine;

namespace ZombieGame
{
    /// <summary>The two guns in the player's hand: which one is out, the trigger, where the shot goes, the aiming ring.</summary>
    [DefaultExecutionOrder(-40)]
    public class ZGuns : MonoBehaviour
    {
        public ZRig rig;
        public ZGun pistol, machineGun;
        [Tooltip("Ring where the shot will land: white, red on a body, yellow on a head.")] public Transform dot;
        public Renderer dotRenderer;
        public LineRenderer beam;

        public ZGun Current { get; private set; }
        public int Shots { get; private set; }
        public int Hits { get; private set; }
        public int Heads { get; private set; }
        /// <summary>Aim line of this frame.</summary>
        public Vector3 AimFrom { get; private set; }
        public Vector3 AimDirection { get; private set; } = Vector3.forward;
        /// <summary>Time of the last shot, for tests.</summary>
        public float LastShotTime { get; private set; } = -10f;

        MaterialPropertyBlock _mpb;
        static readonly int ColorId = Shader.PropertyToID("_Color");
        bool _dryClick;

        void Awake()
        {
            _mpb = new MaterialPropertyBlock();
            Current = pistol;
        }

        void Start()
        {
            machineGun.Show(false);
            machineGun.gameObject.SetActive(false);
            pistol.Show(true);
        }

        public void ResetForGame()
        {
            pistol.Refill();
            machineGun.Refill();
            Shots = Hits = Heads = 0;
        }

        public void Select(GunKind k)
        {
            var next = k == GunKind.Pistol ? pistol : machineGun;
            if (next == Current) return;
            Current.Show(false);
            Current = next;
            Current.Show(true);
            ZAudio.Play("switch", transform.position, 0.6f);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (rig.SwitchDown) Select(Current.kind == GunKind.Pistol ? GunKind.MachineGun : GunKind.Pistol);
            if (rig.SelectGun >= 0) Select((GunKind)rig.SelectGun);
            if (rig.ReloadDown) Current.StartReload();

            AimFrom = transform.position + transform.up * 0.035f;
            AimDirection = transform.forward;

            bool pulled = rig.FireHeld, first = rig.FireDown && rig.FireHand == rig.GunHand;
            if (!pulled) _dryClick = false;
            bool wants = Current.automatic ? pulled : first;
            if (wants && Current.Ready)
            {
                if (Current.Loaded > 0) Shoot();
                else if (Current.Reserve != 0) Current.StartReload();
                else if (!_dryClick)
                {
                    _dryClick = true;
                    ZAudio.Play("empty", transform.position, 0.8f);
                    ZFx.Text(transform.position + transform.forward * 0.4f + Vector3.up * 0.12f, "총알 없음!", new Color(1f, 0.6f, 0.5f), 0.35f);
                    Select(GunKind.Pistol);
                }
            }
            Current.Animate(dt, pulled);
            if (Current.Loaded == 0 && Current.Cooldown <= 0f && !Current.Reloading) Current.StartReload();
            Dot();
        }

        void Shoot()
        {
            var gun = Current;
            Transform muzzle = gun.Muzzle;
            Vector3 at = muzzle.position;
            gun.Kick();
            Shots++;
            LastShotTime = Time.time;
            bool mg = gun.kind == GunKind.MachineGun;

            Vector2 s = Random.insideUnitCircle * gun.spreadDegrees;
            Vector3 dir = transform.rotation * Quaternion.Euler(s.y, s.x, 0f) * Vector3.forward;
            Physics.SyncTransforms();
            bool any = Physics.Raycast(AimFrom, dir, out var hit, 60f, ZLayers.ShotMask, QueryTriggerInteraction.Collide);
            var box = any ? hit.collider.GetComponent<ZHitBox>() : null;
            // a little help: a near miss still counts
            if (box == null && Physics.SphereCast(AimFrom, 0.055f, dir, out var near, any ? hit.distance + 0.2f : 60f, 1 << ZLayers.Body, QueryTriggerInteraction.Collide))
            {
                var b = near.collider.GetComponent<ZHitBox>();
                if (b != null) { box = b; hit = near; any = true; }
            }
            Vector3 end = any ? hit.point : AimFrom + dir * 40f;

            // muzzle
            float k = mg ? 0.8f : 1f;
            ZFx.Burst(at + dir * 0.05f, 0.30f * k, new Color(1f, 0.86f, 0.5f), 0.06f);
            ZFx.Glow(at + dir * 0.04f, 0.42f * k, new Color(1f, 0.62f, 0.25f, 0.8f), 0.09f);
            ZFx.Light(at, new Color(1f, 0.72f, 0.4f), 1.7f * k, 5f, 0.07f);
            ZFx.Puff(at + dir * 0.08f, new Color(0.92f, 0.90f, 1f), mg ? 1 : 3, 0.045f, 0.35f, dir * 0.7f);
            ZFx.Dart(at, end);
            if (gun.ejection != null)
                ZFx.Casing(gun.ejection.position, transform.right * Random.Range(0.9f, 1.4f) + transform.up * Random.Range(1.1f, 1.7f) - transform.forward * 0.3f);
            ZAudio.Play(mg ? "mg" : "pistol", at, 1f, Random.Range(0.96f, 1.04f), 0f, 0.55f);
            if (Random.value < (mg ? 0.35f : 1f)) ZAudio.Play("casing", transform.position + transform.right * 0.4f, 0.25f, Random.Range(1.2f, 1.6f), 0.42f);

            if (!any) return;
            if (box != null && box.zombie != null)
            {
                Hits++;
                if (box.head) Heads++;
                box.zombie.Hit(gun.damage * (box.head ? gun.headFactor : 1f), hit.point, dir, box.head);
            }
            else if (box != null && box.pumpkin != null)
            {
                Hits++;
                box.pumpkin.Hit(hit.point);
            }
            else
            {
                ZFx.Dirt(hit.point, 3, 1.1f);
                ZFx.Puff(hit.point, new Color(0.65f, 0.6f, 0.8f), 2, 0.06f, 0.4f);
                ZAudio.Play("dirt", hit.point, 0.35f, Random.Range(0.9f, 1.2f));
            }
        }

        void Dot()
        {
            if (dot == null) return;
            bool on = Current.isActiveAndEnabled && !Current.Reloading;
            dotRenderer.enabled = on;
            if (beam != null) beam.enabled = on;
            if (!on) return;
            bool any = Physics.Raycast(AimFrom, AimDirection, out var hit, 40f, ZLayers.ShotMask, QueryTriggerInteraction.Collide);
            Vector3 p = any ? hit.point : AimFrom + AimDirection * 25f;
            var box = any ? hit.collider.GetComponent<ZHitBox>() : null;
            Vector3 eye = rig.head.transform.position;
            float d = Vector3.Distance(eye, p);
            dot.position = p - AimDirection * 0.03f;
            dot.rotation = Quaternion.LookRotation(p - eye);
            dot.localScale = Vector3.one * (d * (box != null ? 0.046f : 0.032f));
            Color c = box == null ? Color.white : box.head ? new Color(1f, 0.88f, 0.25f, 1f) : new Color(1f, 0.45f, 0.36f, 1f);
            _mpb.SetColor(ColorId, c);
            dotRenderer.SetPropertyBlock(_mpb);
            if (beam != null)
            {
                Vector3 a = Current.muzzles[0].position + AimDirection * 0.03f;
                beam.SetPosition(0, a);
                beam.SetPosition(1, a + AimDirection * Mathf.Min(2.4f, Vector3.Distance(a, p)));
            }
        }
    }
}
