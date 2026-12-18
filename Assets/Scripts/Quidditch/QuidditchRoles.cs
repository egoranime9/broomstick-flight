using System.Collections.Generic;
using UnityEngine;

public partial class QuidditchMatch
{
    readonly Dictionary<QRole, GameObject> _roleModels = new Dictionary<QRole, GameObject>();
    public QuidditchBeaterBat BeaterBat { get; private set; }
    public bool KeeperRestartPending => _keeperRestartPending;
    bool _keeperRestartPending, _keeperRestartDelivered;
    float _keeperDeliveryAt;
    public Vector3 KeeperRestartSpot => HoopCenter(_human.Team) + AttackDirection(_human.Team) * 3f;

    public static string RoleName(QRole role)
    {
        switch (role)
        {
            case QRole.Keeper: return "ВРАТАРЬ";
            case QRole.Beater: return "ЗАГОНЩИК";
            case QRole.Seeker: return "ЛОВЕЦ";
            default: return "ОХОТНИК";
        }
    }
    void InitializeRoles()
    {
        var cache = new GameObject("Role Model Templates"); cache.transform.SetParent(transform, false);
        foreach (var player in _players)
        {
            if (player == null || player.IsHuman || _roleModels.ContainsKey(player.Role)) continue;
            var rider = player.transform.Find("Rider");
            if (rider == null) continue;
            var model = Instantiate(rider.gameObject, cache.transform, false);
            model.SetActive(false); _roleModels[player.Role] = model;
        }
        BeaterBat = QuidditchBeaterBat.Create(this, _head);
        var keeper = gameObject.AddComponent<QuidditchKeeperControls>();
        keeper.Initialize(this);
    }
    Vector3 RoleHome(QRole role, QTeam team)
    {
        Vector3 direction = AttackDirection(team);
        switch (role)
        {
            case QRole.Keeper: return HoopCenter(team) + direction * 3f - Vector3.up * 0.55f;
            case QRole.Beater: return FieldCenter - direction * 12f + Vector3.up * 18f;
            case QRole.Seeker: return FieldCenter - direction * 5f + Vector3.up * 28f;
            default: return FieldCenter - direction * 15f + Vector3.up * 10f;
        }
    }
    void ReplaceRoleModel(QuidditchPlayer player, QRole role)
    {
        var look = player.GetComponent<RiderLook>();
        if (look == null) return;
        if (_roleModels.TryGetValue(role, out var template))
        {
            var old = player.transform.Find("Rider");
            if (old != null) { old.gameObject.SetActive(false); Destroy(old.gameObject); }
            var model = Instantiate(template, player.transform, false);
            model.name = "Rider"; model.SetActive(true);
            Transform Find(string name)
            {
                foreach (var t in model.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
                return null;
            }
            look.armLeft = Find(role == QRole.Keeper ? "Rider_Arm_L_Keeper" : "Rider_Arm_L");
            look.armRight = Find(role == QRole.Keeper ? "Rider_Arm_R_Keeper" : "Rider_Arm_R");
            look.bat = Find("Rider_Bat"); look.cape = Find("Rider_Cape"); look.body = Find("Rider_Body");
        }
        look.Configure(player.Team == QTeam.Red ? 2 : 10, role == QRole.Keeper ? 1 : role == QRole.Seeker ? 7 : role == QRole.Beater ? 5 : 3);
    }
    void BeginKeeperRestart()
    {
        _keeperRestartPending = true; _keeperRestartDelivered = false;
        quaffle.Park(KeeperRestartSpot);
        Say("Твой ввод: вернись к своим кольцам, возьми квоффл и отдай пас", 3f);
    }
    void UpdateKeeperRestart()
    {
        if (!_keeperRestartPending || !IsLive || _human == null || _human.IsStunned || _head == null) return;
        if (_keeperRestartDelivered)
        {
            if (Time.time - _keeperDeliveryAt < 6f) return;
            quaffle.Park(KeeperRestartSpot); _keeperRestartDelivered = false;
        }
        if (Vector3.Distance(_human.BodyPoint, KeeperRestartSpot) > 10f) return;
        Vector3 forward = Vector3.ProjectOnPlane(_head.forward, Vector3.up).normalized;
        if (forward.sqrMagnitude < 0.1f) forward = AttackDirection(_human.Team);
        quaffle.Throw(_head.position - Vector3.up * 0.35f + forward * 0.5f, Vector3.zero, null, _human);
        _keeperRestartDelivered = true; _keeperDeliveryAt = Time.time;
    }
    public void OnKeeperDeflected(QuidditchPlayer player)
    {
        if (IsPenalty && player != null && player == _penaltyKeeper)
        {
            ClearPenalty(); SetPhase(Phase.Playing);
            Say("Вратарь отбил штрафной — игра продолжается", 3f);
        }
    }
    void KeeperHint(out string body, out Vector3? target, out string label)
    {
        label = "DEFEND"; target = HoopCenter(_human.Team);
        if (_keeperRestartPending)
        {
            target = _keeperRestartDelivered ? quaffle.transform.position : KeeperRestartSpot;
            label = _keeperRestartDelivered ? "QUAFFLE" : "RESTART";
            body = _keeperRestartDelivered ? "Твой ввод: поймай квоффл хватом и отдай пас нажатием стика (F)" : "Вернись к своим кольцам — судья передаст мяч для ввода";
            return;
        }
        if (quaffle.IsHeld)
        {
            body = "Мяч у тебя: взмах и отпусти хват либо смотри на своего и нажми стик (F)";
            var teammate = _chaserControls.Target;
            if (teammate != null) { target = teammate.BodyPoint; label = "PASS"; }
            return;
        }
        body = "Защищай три кольца. Лови хватом вблизи или отбивай квоффл движением свободной руки";
        if (IsPenalty) body = "Штрафной соперника: встань у своих колец. Лови хватом или отбей рукой";
        if (quaffle.State == Quaffle.QuaffleState.Free && Vector3.Distance(quaffle.transform.position, _human.BodyPoint) < 35f)
        { target = quaffle.transform.position; label = "QUAFFLE"; }
    }
    void BeaterHint(out string body, out Vector3? target, out string label)
    {
        body = BeaterBat != null && BeaterBat.IsHeld ? "Отбей бладжер взмахом биты. Направление взмаха задаёт удар" : "Возьми биту у ведущей руки. Вернуть биту — нажатие стика (F)";
        target = null; label = "";
        if (IsPenalty) { body = "Штрафной: не вмешивайся в розыгрыш. Бита снова активна после свистка"; return; }
        if (BeaterBat == null) return;
        if (!BeaterBat.IsHeld) { target = BeaterBat.transform.position; label = "BAT"; return; }
        Bludger nearest = null;
        foreach (var b in bludgers)
            if (b != null && b.Active && (nearest == null || Vector3.Distance(b.transform.position, _human.BodyPoint) < Vector3.Distance(nearest.transform.position, _human.BodyPoint))) nearest = b;
        if (nearest != null) { target = nearest.transform.position; label = "BLUDGER"; }
    }
}
