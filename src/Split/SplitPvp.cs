using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// PvP (the PVP option): the players' weapons hurt each other.
    /// <list type="bullet">
    /// <item>Each player has a hidden hit-box (body and head) that the game's weapon code hits as it hits an enemy,
    /// with a stand-in enemy identity that's never woken up. Its colliders are off except while the other player's
    /// weapon looks for targets (a beam, a punch, the shotgun's close-range blast), so enemies, hazards, water and
    /// the player's own shots never meet it.</item>
    /// <item>Physical projectiles (pellets, nails, saws, rockets, cannonballs, screwdrivers, thrown chainsaws) are
    /// checked each physics step against the other player's body and, on contact, get the game's own enemy hit
    /// with that hit-box.</item>
    /// <item>A hit on a hit-box becomes damage to that player: the weapon's damage to an enemy times
    /// <see cref="HealthPerUnit"/> (heads count double, like a crit), at most <see cref="MaxPerFrame"/> a frame.</item>
    /// <item>Explosions hurt the other player as friendly fire does (their own damage to players); ones the game makes
    /// harmless to players (a player's rockets) deal their enemy damage.</item>
    /// <item>Coins (option "coins target players"): a coin with no other coin to bounce to shoots the other player
    /// when they're nearer than any enemy it can see.</item>
    /// </list>
    /// </summary>
    internal static class SplitPvp
    {
        /// <summary>Player health per point of damage a weapon would deal to an enemy (a revolver shot is 1).</summary>
        public const float HealthPerUnit = 12f;

        /// <summary>The most one player can take from the other in one frame (a point-blank shotgun is many hits).</summary>
        public const int MaxPerFrame = 70;

        /// <summary>How far coins look for a player to shoot (the game's coin vision range).</summary>
        private const float CoinRange = 120f;

        private sealed class Hitbox
        {
            public int Slot;
            public GameObject Root;
            public Rigidbody Body;
            public CapsuleCollider Capsule;
            public SphereCollider Head;
            public EnemyIdentifier Identity;
        }

        private enum Kind
        {
            Projectile,
            Nail,
            Grenade,
            Cannonball,
            Harpoon,
            Chainsaw,
        }

        private sealed class Tracked
        {
            public Component Shot;
            public Rigidbody Body;
            public Kind Kind;
            public int Owner;
            public Vector3 Last;
        }

        private static readonly Hitbox[] Hitboxes = new Hitbox[2];
        private static readonly List<Tracked> Shots = new List<Tracked>();
        private static readonly float[] Pending = new float[2];
        private static readonly int[] PendingFrom = { Owners.None, Owners.None };
        private static SplitSession session;
        private static int openSlot = Owners.None;
        private static int openDepth;

        private static readonly MethodInfo ProjectileHit = AccessTools.Method(typeof(Projectile), "Collided");
        private static readonly MethodInfo NailHit = AccessTools.Method(typeof(Nail), "TouchEnemy");
        private static readonly MethodInfo HarpoonHit = AccessTools.Method(typeof(Harpoon), "OnTriggerEnter");
        private static readonly MethodInfo ChainsawHit = AccessTools.Method(typeof(Chainsaw), "TouchEnemy");
        private static readonly MethodInfo CoinBeam = AccessTools.Method(typeof(Coin), "SpawnBeam");
        private static readonly AccessTools.FieldRef<Coin, GameObject> CoinAltBeam = AccessTools.FieldRefAccess<Coin, GameObject>("altBeam");
        private static readonly AccessTools.FieldRef<Coin, SphereCollider> CoinCollider = AccessTools.FieldRefAccess<Coin, SphereCollider>("scol");
        private static readonly FieldInfo CoinPending = AccessTools.Field(typeof(Coin), "pendingBeamHits");

        /// <summary>For the test bridge: hits landed, damage dealt to each player, coin shots at players.</summary>
        public static int Hits { get; private set; }

        public static readonly int[] Taken = new int[2];

        public static int CoinShots { get; private set; }

        public static bool On => session != null && SplitOptions.Pvp;

        public static void Begin(SplitSession current)
        {
            End();
            session = current;
            foreach (PlayerRig rig in current.Rigs)
            {
                Hitboxes[rig.Slot] = Create(rig);
            }
            Plugin.Log.LogInfo($"PvP: hit-boxes ready (PvP {(SplitOptions.Pvp ? "on" : "off")}, coins at players {(ModConfig.PvpCoins.Value ? "on" : "off")})");
        }

        public static void End()
        {
            for (int i = 0; i < Hitboxes.Length; i++)
            {
                if (Hitboxes[i]?.Root != null)
                {
                    Object.Destroy(Hitboxes[i].Root);
                }
                Hitboxes[i] = null;
                Pending[i] = 0f;
                PendingFrom[i] = Owners.None;
                Taken[i] = 0;
            }
            Shots.Clear();
            openSlot = Owners.None;
            openDepth = 0;
            Hits = 0;
            CoinShots = 0;
            session = null;
        }

        /// <summary>A hit-box: a kinematic body on the enemies' limb layer, with colliders off until needed.</summary>
        private static Hitbox Create(PlayerRig rig)
        {
            GameObject root = new GameObject($"PvP Hitbox (Player {rig.Slot + 1})");
            root.SetActive(false);
            root.layer = 10;
            root.tag = "Body";
            Rigidbody body = root.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            CapsuleCollider capsule = root.AddComponent<CapsuleCollider>();
            capsule.enabled = false;

            GameObject head = new GameObject("Head");
            head.layer = 10;
            head.tag = "Head";
            head.transform.SetParent(root.transform, false);
            SphereCollider headCollider = head.AddComponent<SphereCollider>();
            headCollider.enabled = false;

            // The stand-in enemy identity is never switched on, so it never wakes up, registers or counts as an enemy.
            GameObject identityObject = new GameObject("Identity");
            identityObject.SetActive(false);
            identityObject.transform.SetParent(root.transform, false);
            EnemyIdentifier identity = identityObject.AddComponent<EnemyIdentifier>();
            identity.enemyType = EnemyType.Filth;
            // Enemies' beams pass through it (their projectiles never meet it: its colliders are off).
            identity.immuneToFriendlyFire = true;

            // The links the weapons follow from a collider to its enemy. Off, so they never run their own checks
            // (their first-frame check would delete an object far from where it started).
            foreach (GameObject part in new[] { root, head })
            {
                EnemyIdentifierIdentifier link = part.AddComponent<EnemyIdentifierIdentifier>();
                link.eid = identity;
                link.enabled = false;
            }
            root.SetActive(true);
            Hitbox hitbox = new Hitbox { Slot = rig.Slot, Root = root, Body = body, Capsule = capsule, Head = headCollider, Identity = identity };
            Place(hitbox);
            return hitbox;
        }

        private static bool Targetable(int slot)
        {
            NewMovement nm = session?.Rigs[slot]?.Movement;
            return nm != null && !nm.dead && nm.hp > 0 && nm.gameObject.activeInHierarchy && !nm.levelOver;
        }

        /// <summary>Puts a hit-box where its player is, shaped like their body; the head where their eyes are.</summary>
        private static void Place(Hitbox hitbox)
        {
            PlayerRig rig = session?.Rigs[hitbox.Slot];
            NewMovement nm = rig?.Movement;
            if (nm == null || hitbox.Root == null)
            {
                return;
            }
            Transform player = nm.transform;
            CapsuleCollider shape = nm.playerCollider;
            hitbox.Root.transform.SetPositionAndRotation(player.position, player.rotation);
            hitbox.Body.position = player.position;
            hitbox.Body.rotation = player.rotation;
            if (shape != null)
            {
                hitbox.Capsule.center = player.InverseTransformPoint(shape.transform.TransformPoint(shape.center));
                hitbox.Capsule.height = shape.height;
                hitbox.Capsule.radius = shape.radius;
                hitbox.Capsule.direction = shape.direction;
                hitbox.Head.radius = shape.radius * 1.1f;
            }
            Transform eyes = rig.MainCamera != null ? rig.MainCamera.transform : player;
            hitbox.Head.transform.localPosition = player.InverseTransformPoint(eyes.position);
        }

        private static Hitbox Find(EnemyIdentifier eid)
        {
            foreach (Hitbox hitbox in Hitboxes)
            {
                if (hitbox != null && ReferenceEquals(hitbox.Identity, eid))
                {
                    return hitbox;
                }
            }
            return null;
        }

        /// <summary>Whether this enemy identity is a player's stand-in (never a real enemy).</summary>
        public static bool IsHitbox(EnemyIdentifier eid)
        {
            return session != null && Find(eid) != null;
        }

        /// <summary>The player whose attack a component is (their gun, fist, bullet), or -1.</summary>
        public static int AttackerOf(Component component)
        {
            SplitOwner owner = component != null ? Owners.OwnerOf(component) : null;
            return (object)owner != null && owner.IsPlayers ? owner.Slot : Owners.None;
        }

        /// <summary>
        /// A player's weapon is about to look for targets: the other player's hit-box is switched on until
        /// <see cref="Close"/>. Returns what Close needs (-1: nothing was opened).
        /// </summary>
        public static int Open(int attacker)
        {
            if (!On || attacker < 0)
            {
                return Owners.None;
            }
            int target = 1 - attacker;
            if (openDepth > 0)
            {
                openDepth++;
                return openSlot;
            }
            Hitbox hitbox = Hitboxes[target];
            if (hitbox?.Root == null || !Targetable(target))
            {
                return Owners.None;
            }
            Place(hitbox);
            hitbox.Capsule.enabled = true;
            hitbox.Head.enabled = true;
            openSlot = target;
            openDepth = 1;
            return target;
        }

        public static void Close(int opened)
        {
            if (opened < 0 || openDepth == 0)
            {
                return;
            }
            if (--openDepth > 0)
            {
                return;
            }
            Hitbox hitbox = Hitboxes[openSlot];
            if (hitbox?.Root != null)
            {
                hitbox.Capsule.enabled = false;
                hitbox.Head.enabled = false;
            }
            openSlot = Owners.None;
        }

        /// <summary>
        /// Before EnemyIdentifier.DeliverDamage on a player's stand-in: the hit becomes damage to that player (if it's
        /// the other player's attack). The game's own enemy damage never runs on a stand-in (false).
        /// </summary>
        public static bool BeforeDeliverDamage(EnemyIdentifier eid, GameObject target, float multiplier, float critMultiplier, GameObject sourceWeapon, bool fromExplosion)
        {
            Hitbox hitbox = session != null ? Find(eid) : null;
            if (hitbox == null)
            {
                return true;
            }
            string hitter = eid.hitter ?? "";
            // Explosions hurt players through their own player damage (friendly fire), not through the stand-in.
            if (!On || fromExplosion || hitter.Contains("explosion"))
            {
                return false;
            }
            int attacker = sourceWeapon != null ? AttackerOf(sourceWeapon.transform) : Owners.None;
            if (attacker < 0 && PlayerContext.Active)
            {
                attacker = PlayerContext.Current;
            }
            if (attacker < 0 || attacker == hitbox.Slot)
            {
                return false;
            }
            float units = Mathf.Max(0f, multiplier);
            if (target != null && target.CompareTag("Head"))
            {
                units *= 1f + Mathf.Max(1f, critMultiplier);
            }
            Damage(attacker, hitbox.Slot, units * HealthPerUnit, hitter);
            return false;
        }

        /// <summary>
        /// The other player's explosion just reached a player. Explosions the game makes harmless to players (a
        /// player's rockets) deal their enemy damage instead; the others already hurt them (friendly fire).
        /// </summary>
        public static void ExplosionHit(Explosion explosion, int attacker, int target)
        {
            if (!On || explosion.enemy || (explosion.damage > 0 && explosion.playerDamageOverride != 0))
            {
                return;
            }
            // Only the other player's own attack (not a level's blast that went off while acting for them).
            int maker = explosion.sourceWeapon != null ? AttackerOf(explosion.sourceWeapon.transform) : AttackerOf(explosion);
            if (maker != attacker)
            {
                return;
            }
            // A rocket's blast is two spheres: a bigger outer one that only launches, and a damaging inner one
            // (which hurts the other player through friendly fire). Caught only by the outer one, a near miss stings.
            float units = EnemyUnits(explosion);
            if (units <= 0f)
            {
                units = 1f;
            }
            Damage(attacker, target, units * HealthPerUnit, $"explosion {explosion.name}: damage {explosion.damage}, enemy x{explosion.enemyDamageMultiplier:F2}, player {explosion.playerDamageOverride}");
        }

        /// <summary>What an explosion deals an enemy, in the weapons' damage points.</summary>
        private static float EnemyUnits(Explosion explosion)
        {
            return explosion.damage > 0 && explosion.enemyDamageMultiplier > 0f ? explosion.damage / 10f * explosion.enemyDamageMultiplier : 0f;
        }

        /// <summary>Adds a hit to what a player takes this frame (applied once, at the end of the frame).</summary>
        private static void Damage(int attacker, int target, float health, string what)
        {
            if (health <= 0f || !Targetable(target))
            {
                return;
            }
            Pending[target] += health;
            PendingFrom[target] = attacker;
            Hits++;
            if (Hits <= 200)
            {
                Plugin.Log.LogInfo($"PvP: player {attacker + 1} hit player {target + 1} ({what}, {health:F0})");
            }
        }

        /// <summary>End of the frame: each player takes what the other dealt them this frame, as one hurt.</summary>
        public static void ApplyPending()
        {
            if (session == null)
            {
                return;
            }
            for (int slot = 0; slot < 2; slot++)
            {
                float health = Pending[slot];
                if (health <= 0f)
                {
                    continue;
                }
                Pending[slot] = 0f;
                int damage = Mathf.Clamp(Mathf.RoundToInt(health), 1, MaxPerFrame);
                NewMovement nm = session.Rigs[slot]?.Movement;
                if (nm == null || !Targetable(slot))
                {
                    continue;
                }
                int previous = PlayerContext.Enter(slot);
                int source = SplitDamage.Source;
                SplitDamage.Source = Owners.None;
                try
                {
                    int before = nm.hp;
                    // No moment of invincibility after a PvP hit: rapid weapons (nails, pellets) add up, and the
                    // frame cap keeps any one burst from being more than a heavy hit.
                    nm.GetHurt(damage, false);
                    Taken[slot] += Mathf.Max(0, before - nm.hp);
                }
                finally
                {
                    SplitDamage.Source = source;
                    PlayerContext.Exit(previous);
                }
            }
        }

        /// <summary>A player's projectile started: watched each physics step for the other player's body.</summary>
        public static void Track(Component shot)
        {
            if (session == null || shot == null)
            {
                return;
            }
            Kind kind;
            switch (shot)
            {
                case Projectile projectile when projectile.playerBullet || projectile.friendly:
                    kind = Kind.Projectile;
                    break;
                case Nail nail when !nail.enemy:
                    kind = Kind.Nail;
                    break;
                case Grenade grenade when !grenade.enemy:
                    kind = Kind.Grenade;
                    break;
                case Cannonball _:
                    kind = Kind.Cannonball;
                    break;
                case Harpoon _:
                    kind = Kind.Harpoon;
                    break;
                case Chainsaw _:
                    kind = Kind.Chainsaw;
                    break;
                default:
                    return;
            }
            int owner = AttackerOf(shot);
            if (owner < 0)
            {
                return;
            }
            Shots.Add(new Tracked { Shot = shot, Body = shot.GetComponent<Rigidbody>(), Kind = kind, Owner = owner, Last = shot.transform.position });
        }

        /// <summary>
        /// Each physics step, before the game's: projectiles that passed through the other player's body since the
        /// last step, or will in this one, hit them. (Looking ahead matters: a rocket that touches one of the body's
        /// small colliders in the physics step blows up there, harmlessly, before it's checked again.)
        /// </summary>
        public static void FixedTick()
        {
            if (session == null)
            {
                return;
            }
            bool on = On;
            for (int i = Shots.Count - 1; i >= 0; i--)
            {
                Tracked tracked = Shots[i];
                Component shot = tracked.Shot;
                if (shot == null)
                {
                    Shots.RemoveAt(i);
                    continue;
                }
                Vector3 now = shot.transform.position;
                Vector3 last = tracked.Last;
                tracked.Last = now;
                if (!on || !shot.gameObject.activeInHierarchy)
                {
                    continue;
                }
                int target = 1 - tracked.Owner;
                if (!Targetable(target))
                {
                    continue;
                }
                float radius = Radius(tracked.Kind);
                Vector3 next = tracked.Body != null && !tracked.Body.isKinematic ? now + tracked.Body.velocity * Time.fixedDeltaTime : now;
                if (!Touches(target, last, now, radius) && !Touches(target, now, next, radius))
                {
                    continue;
                }
                // Saws (sawblades, thrown chainsaws) grind and keep going; everything else is spent by its hit.
                bool keeps = (tracked.Shot is Nail nail && nail.sawblade) || tracked.Kind == Kind.Chainsaw;
                if (Hit(tracked, target) && !keeps)
                {
                    Shots.RemoveAt(i);
                }
            }
        }

        private static float Radius(Kind kind)
        {
            switch (kind)
            {
                case Kind.Grenade:
                case Kind.Cannonball:
                    return 0.5f;
                case Kind.Chainsaw:
                    return 0.8f;
                default:
                    return 0.25f;
            }
        }

        /// <summary>Whether the path from <paramref name="from"/> to <paramref name="to"/> passes through a player's body.</summary>
        private static bool Touches(int slot, Vector3 from, Vector3 to, float margin)
        {
            NewMovement nm = session.Rigs[slot].Movement;
            CapsuleCollider shape = nm.playerCollider;
            if (shape == null)
            {
                return false;
            }
            Transform t = shape.transform;
            Vector3 center = t.TransformPoint(shape.center);
            Vector3 axis = shape.direction == 0 ? t.right : shape.direction == 2 ? t.forward : t.up;
            float scale = Mathf.Max(Mathf.Abs(t.lossyScale.x), Mathf.Abs(t.lossyScale.y), Mathf.Abs(t.lossyScale.z));
            float radius = shape.radius * scale;
            float half = Mathf.Max(0f, shape.height * scale * 0.5f - radius);
            Vector3 a = center - axis * half;
            Vector3 b = center + axis * half;
            return SegmentDistance(from, to, a, b) <= radius + margin;
        }

        /// <summary>The shortest distance between two line segments.</summary>
        private static float SegmentDistance(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2)
        {
            Vector3 d1 = q1 - p1;
            Vector3 d2 = q2 - p2;
            Vector3 r = p1 - p2;
            float a = Vector3.Dot(d1, d1);
            float e = Vector3.Dot(d2, d2);
            float f = Vector3.Dot(d2, r);
            float s;
            float t;
            if (a <= 1e-8f && e <= 1e-8f)
            {
                return (p1 - p2).magnitude;
            }
            if (a <= 1e-8f)
            {
                s = 0f;
                t = Mathf.Clamp01(f / e);
            }
            else
            {
                float c = Vector3.Dot(d1, r);
                if (e <= 1e-8f)
                {
                    t = 0f;
                    s = Mathf.Clamp01(-c / a);
                }
                else
                {
                    float b = Vector3.Dot(d1, d2);
                    float denom = a * e - b * b;
                    s = denom != 0f ? Mathf.Clamp01((b * f - c * e) / denom) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f)
                    {
                        t = 0f;
                        s = Mathf.Clamp01(-c / a);
                    }
                    else if (t > 1f)
                    {
                        t = 1f;
                        s = Mathf.Clamp01((b - c) / a);
                    }
                }
            }
            return ((p1 + d1 * s) - (p2 + d2 * t)).magnitude;
        }

        /// <summary>The game's own "this projectile touched an enemy", with the other player's hit-box. True if it landed.</summary>
        private static bool Hit(Tracked tracked, int target)
        {
            Hitbox hitbox = Hitboxes[target];
            if (hitbox?.Root == null)
            {
                return false;
            }
            int opened = Open(tracked.Owner);
            int previous = PlayerContext.Enter(tracked.Owner);
            try
            {
                switch (tracked.Kind)
                {
                    case Kind.Projectile:
                        ProjectileHit?.Invoke(tracked.Shot, new object[] { hitbox.Capsule });
                        break;
                    case Kind.Nail:
                        NailHit?.Invoke(tracked.Shot, new object[] { hitbox.Capsule.transform });
                        break;
                    case Kind.Grenade:
                        ((Grenade)tracked.Shot).Collision(hitbox.Capsule);
                        break;
                    case Kind.Cannonball:
                        ((Cannonball)tracked.Shot).Collide(hitbox.Capsule);
                        break;
                    case Kind.Harpoon:
                        HarpoonHit?.Invoke(tracked.Shot, new object[] { hitbox.Capsule });
                        break;
                    case Kind.Chainsaw:
                        ChainsawHit?.Invoke(tracked.Shot, new object[] { hitbox.Capsule.transform });
                        break;
                }
                return true;
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning($"PvP: a {tracked.Kind} hit on player {target + 1} failed: {e.GetBaseException().Message}");
                return true;
            }
            finally
            {
                PlayerContext.Exit(previous);
                Close(opened);
            }
        }

        /// <summary>Every frame: the hit-boxes follow their players (things stuck in them, like saws, follow too).</summary>
        public static void Follow()
        {
            if (session == null || !SplitOptions.Pvp)
            {
                return;
            }
            foreach (Hitbox hitbox in Hitboxes)
            {
                if (hitbox != null && openDepth == 0)
                {
                    Place(hitbox);
                }
            }
        }

        /// <summary>
        /// Before a coin bounces a shot (Coin.ReflectRevolver). With "coins target players" on, a player's coin that
        /// has no other coin to bounce to shoots the other player when they're nearer than any enemy or explosive it
        /// can see. False: the coin shot the player (the game's own bounce is skipped).
        /// </summary>
        public static bool BeforeCoinBounce(Coin coin)
        {
            if (!On || !SplitOptions.PvpCoins || coin == null || coin.shotByEnemy)
            {
                return true;
            }
            string why = CoinDecision(coin, out int owner, out int target, out Vector3 hitPoint, out Vector3 aim);
            if (why != null)
            {
                LastCoinDecision = why;
                return true;
            }
            LastCoinDecision = "shot player " + (target + 1);
            ShootPlayer(coin, owner, target, hitPoint, aim);
            return false;
        }

        /// <summary>For the test bridge: why the last coin did or didn't go for a player.</summary>
        public static string LastCoinDecision { get; private set; }

        /// <summary>Null if the coin should shoot the other player; else why not.</summary>
        private static string CoinDecision(Coin coin, out int owner, out int target, out Vector3 hitPoint, out Vector3 aim)
        {
            target = Owners.None;
            hitPoint = Vector3.zero;
            aim = Vector3.zero;
            owner = AttackerOf(coin);
            if (owner < 0)
            {
                return "not a player's coin";
            }
            target = 1 - owner;
            if (!Targetable(target))
            {
                return "the other player is down";
            }
            // Coins bounce to other coins first; shots split from a beam (a railcannon or a split shot) go on as
            // the game sends them.
            CoinTracker coins = MonoSingleton<CoinTracker>.Instance;
            if (coins != null && coins.revolverCoinsList.Count > 1)
            {
                return "another coin to bounce to";
            }
            if (!TryPeekPending(coin, out hitPoint, out GameObject altBeam) || altBeam != null)
            {
                return "a beam's bounce";
            }
            Vector3 from = coin.transform.position;
            aim = session.Rigs[target].Movement.transform.position + Vector3.up * 0.5f;
            Hitbox hitbox = Hitboxes[target];
            if (hitbox?.Root != null)
            {
                Place(hitbox);
                aim = hitbox.Capsule.transform.TransformPoint(hitbox.Capsule.center);
            }
            float distance = Vector3.Distance(from, aim);
            int environment = LayerMaskDefaults.Get(LMD.Environment);
            if (distance > CoinRange)
            {
                return "too far";
            }
            if (Physics.Linecast(from, aim, environment, QueryTriggerInteraction.Ignore))
            {
                return "a wall in the way";
            }
            if (SomethingNearer(from, distance, environment))
            {
                return "an enemy or explosive nearer";
            }
            return null;
        }

        /// <summary>An enemy or explosive the coin can see, nearer than the player.</summary>
        private static bool SomethingNearer(Vector3 from, float distance, int environment)
        {
            EnemyTracker enemies = MonoSingleton<EnemyTracker>.Instance;
            if (enemies != null)
            {
                foreach (EnemyIdentifier eid in enemies.GetCurrentEnemies())
                {
                    if (eid == null || eid.dead)
                    {
                        continue;
                    }
                    Vector3 at = eid.weakPoint != null && eid.weakPoint.activeInHierarchy ? eid.weakPoint.transform.position : eid.transform.position;
                    if (Vector3.Distance(from, at) < distance && !Physics.Linecast(from, at, environment, QueryTriggerInteraction.Ignore))
                    {
                        return true;
                    }
                }
            }
            ObjectTracker objects = MonoSingleton<ObjectTracker>.Instance;
            if (objects != null)
            {
                foreach (Grenade grenade in objects.grenadeList)
                {
                    if (grenade != null && !grenade.playerRiding && !grenade.enemy && Vector3.Distance(from, grenade.transform.position) < distance
                        && !Physics.Linecast(from, grenade.transform.position, environment, QueryTriggerInteraction.Ignore))
                    {
                        return true;
                    }
                }
                foreach (Cannonball cannonball in objects.cannonballList)
                {
                    if (cannonball != null && Vector3.Distance(from, cannonball.transform.position) < distance
                        && !Physics.Linecast(from, cannonball.transform.position, environment, QueryTriggerInteraction.Ignore))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>What the coin's next bounce would start from, without taking it yet. False if it can't be read.</summary>
        private static bool TryPeekPending(Coin coin, out Vector3 hitPoint, out GameObject altBeam)
        {
            hitPoint = coin.hitPoint;
            altBeam = CoinAltBeam(coin);
            if (CoinPending == null)
            {
                return false;
            }
            object queue = CoinPending.GetValue(coin);
            if (!(queue is ICollection collection))
            {
                return true;
            }
            if (collection.Count == 0)
            {
                return true;
            }
            object next = AccessTools.Method(queue.GetType(), "Peek").Invoke(queue, null);
            Traverse item = Traverse.Create(next);
            hitPoint = item.Field<Vector3>("hitPoint").Value;
            altBeam = item.Field<GameObject>("altBeam").Value;
            return true;
        }

        /// <summary>The coin's bounce goes to the other player: a beam, the hit, then the coin is used up as the game does.</summary>
        private static void ShootPlayer(Coin coin, int owner, int target, Vector3 hitPoint, Vector3 aim)
        {
            object queue = CoinPending?.GetValue(coin);
            if (queue is ICollection collection && collection.Count > 0)
            {
                AccessTools.Method(queue.GetType(), "Dequeue").Invoke(queue, null);
            }
            coin.hitPoint = hitPoint;
            SphereCollider own = CoinCollider(coin);
            if (own != null)
            {
                own.enabled = false;
            }
            int previous = PlayerContext.Enter(owner);
            try
            {
                if (CoinBeam?.Invoke(coin, null) is GameObject beam && beam.TryGetComponent(out LineRenderer line))
                {
                    line.SetPosition(0, hitPoint == Vector3.zero ? coin.transform.position : hitPoint);
                    line.SetPosition(1, aim);
                    if (coin.power > 2f)
                    {
                        foreach (AudioSource source in line.GetComponents<AudioSource>())
                        {
                            source.pitch = 1f + (coin.power - 2f) / 5f;
                            source.Play();
                        }
                    }
                }
                coin.RicoshotPointsCheck();
            }
            finally
            {
                PlayerContext.Exit(previous);
            }
            CoinShots++;
            Damage(owner, target, Mathf.Max(1f, coin.power) * HealthPerUnit, "coin");

            // As the game finishes a coin: more bounces if it has any, else it's used up.
            coin.hitTimes--;
            object rest = CoinPending?.GetValue(coin);
            if (coin.hitTimes > 0 || (rest is ICollection more && more.Count > 0))
            {
                coin.Invoke("ReflectRevolver", 0.05f);
                return;
            }
            coin.UntrackCoin();
            coin.gameObject.SetActive(false);
            new GameObject().AddComponent<CoinCollector>().coin = coin.gameObject;
            coin.CancelInvoke("GetDeleted");
        }

        /// <summary>For the test bridge.</summary>
        public static object Describe()
        {
            List<object> boxes = new List<object>();
            foreach (Hitbox hitbox in Hitboxes)
            {
                if (hitbox?.Root == null)
                {
                    continue;
                }
                boxes.Add(new
                {
                    player = hitbox.Slot + 1,
                    position = hitbox.Root.transform.position.ToString("F1"),
                    capsule = $"h {hitbox.Capsule.height:F2} r {hitbox.Capsule.radius:F2} center {hitbox.Capsule.center:F2} on {hitbox.Capsule.enabled}",
                    head = $"{hitbox.Head.transform.position:F1} r {hitbox.Head.radius:F2} on {hitbox.Head.enabled}",
                });
            }
            return new
            {
                pvp = SplitOptions.Pvp,
                coins = SplitOptions.PvpCoins,
                hits = Hits,
                taken = Taken,
                coinShots = CoinShots,
                lastCoin = LastCoinDecision,
                tracked = Shots.Count,
                boxes,
            };
        }
    }
}
