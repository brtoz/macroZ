using MacroZ.Core.Models;

namespace MacroZ.Core.Playback;

/// <summary>İşletim sistemine tek bir giriş olayı gönderir. Başarısızlıkta <see cref="InputBlockedException"/> fırlatır.</summary>
public interface IInputSender
{
    void KeyDown(int virtualKey);
    void KeyUp(int virtualKey);
    void MouseDown(MouseButtonKind button);
    void MouseUp(MouseButtonKind button);
    void MoveTo(int x, int y);
    void Wheel(int delta);
}

/// <summary>Basılı girişleri süreç dışına yansıtır; uygulama aniden sonlanırsa bekçi süreç bunları bırakır.</summary>
public interface IHeldInputJournal
{
    void SetKey(int virtualKey, bool held);
    void SetButton(MouseButtonKind button, bool held);
}

/// <summary>Bırakılan tuşların gerçekten bırakıldığını doğrulamak için klavyenin o anki durumunu bildirir.</summary>
public interface IKeyStateProbe
{
    bool IsDown(int virtualKey);

    /// <summary>Tuşu makro değil kullanıcı basılı tutuyorsa <c>true</c>; böyle bir tuş bırakılmaz.</summary>
    bool IsHeldByUser(int virtualKey);
}

/// <summary>Kesintiye uğratılabilir, hassas bekleme.</summary>
public interface IPreciseWaiter
{
    /// <summary>Süre dolana veya <paramref name="wake"/> sinyallenene kadar bekler. Erken dönebilir.</summary>
    void Wait(WaitHandle wake, TimeSpan duration);
}

public sealed class WaitHandleWaiter : IPreciseWaiter
{
    public void Wait(WaitHandle wake, TimeSpan duration) =>
        wake.WaitOne((int)Math.Clamp(Math.Ceiling(duration.TotalMilliseconds), 0, int.MaxValue));
}

public sealed class InputBlockedException(string message) : Exception(message);

public readonly record struct HeldInput(bool IsKey, int Code);

/// <summary>
/// Gönderilen her basma olayını izler ve <see cref="ReleaseAll"/> ile hepsini bırakır.
/// Motor bütün girişleri yalnızca bu sınıf üzerinden gönderir.
/// </summary>
public sealed class HeldInputGuard(IInputSender sender, IHeldInputJournal? journal = null, IKeyStateProbe? probe = null)
{
    private readonly Lock _gate = new();
    private readonly List<HeldInput> _held = [];
    private readonly HashSet<int> _unconfirmed = []; // oturumda basılmış, bırakıldığı henüz doğrulanmamış tuşlar
    private int _session;

    public bool HasHeldInputs { get { lock (_gate) return _held.Count > 0; } }

    /// <summary>Bırakıldığı doğrulanması gereken tuş var mı?</summary>
    public bool HasUnconfirmed { get { lock (_gate) return probe is not null && _unconfirmed.Count > 0; } }

    public void Down(HeldInput input)
    {
        lock (_gate)
        {
            if (input.IsKey) _unconfirmed.Add(input.Code);
            // Önce kaydet, sonra gönder: arada çökülürse fazladan bir "bırak" zararsızdır, tersi değildir.
            if (!_held.Contains(input)) _held.Add(input);
            Journal(input, true);
            if (input.IsKey) sender.KeyDown(input.Code);
            else sender.MouseDown((MouseButtonKind)input.Code);
        }
    }

    public void Up(HeldInput input)
    {
        lock (_gate)
        {
            if (input.IsKey) sender.KeyUp(input.Code);
            else sender.MouseUp((MouseButtonKind)input.Code);
            _held.Remove(input);
            Journal(input, false);
        }
    }

    public void MoveTo(int x, int y) { lock (_gate) sender.MoveTo(x, y); }

    public void Wheel(int delta) { lock (_gate) sender.Wheel(delta); }

    /// <summary>Yeni bir oynatma başlatır: öncekinden kalan basılı girişleri temizler.</summary>
    public int BeginSession()
    {
        lock (_gate)
        {
            _session++;
            ReleaseAll();
            Confirm(resend: false);
            _unconfirmed.Clear();
            return _session;
        }
    }

    /// <summary>
    /// Giriş engelliyken (UAC, kilit ekranı) bırakılamayanlar için tek bir deneme yapar.
    /// Yeni oturumun bastığı tuşlara dokunmaz. Yapılacak iş kalmadıysa <c>true</c> döner.
    /// </summary>
    /// <param name="resend">Tuş bırakılmış görünse de bırakma olayını yeniden gönderir.</param>
    public bool RetryRelease(int session, bool resend = false)
    {
        lock (_gate)
        {
            if (session != _session) return true;
            ReleaseOnce();
            Confirm(resend);
            return _held.Count == 0 && _unconfirmed.Count == 0;
        }
    }

    /// <summary>
    /// SendInput'un başarılı dönmesi tuşun bırakıldığını göstermez: yönetici yetkili bir pencere öndeyken Windows olayı
    /// sessizce atar. Bu yüzden durum sistemden okunur ve hâlâ basılı görünen tuş yeniden bırakılır.
    /// </summary>
    private void Confirm(bool resend)
    {
        foreach (var key in _unconfirmed.ToArray())
        {
            if (probe is null || probe.IsHeldByUser(key))
            {
                _unconfirmed.Remove(key);
                continue;
            }
            var down = probe.IsDown(key);
            if (down || resend)
            {
                try { sender.KeyUp(key); }
                catch (InputBlockedException) { continue; }
            }
            if (!down && !resend) _unconfirmed.Remove(key);
        }
    }

    /// <summary>Basılı kalan her şeyi ters sırayla bırakır ve bırakılanları basılış sırasıyla döndürür.</summary>
    public IReadOnlyList<HeldInput> ReleaseAll()
    {
        lock (_gate)
        {
            if (_held.Count == 0) return [];
            var released = _held.ToArray();
            for (var attempt = 0; attempt < 5 && _held.Count > 0; attempt++)
            {
                if (attempt > 0) Thread.Sleep(20);
                ReleaseOnce();
            }
            return released;
        }
    }

    /// <summary>Uygulama kapanırken kullanılır: hâlâ doğrulanmamış tuşları son bir kez bırakır.</summary>
    public void ReleaseUnconfirmed() { lock (_gate) Confirm(resend: true); }

    private void ReleaseOnce()
    {
        for (var i = _held.Count - 1; i >= 0; i--)
        {
            // Bir tuşun bırakılamaması diğerlerini engellememeli; kalanlar listede tutulup yeniden denenir.
            try { Up(_held[i]); }
            catch (InputBlockedException) { }
        }
    }

    private void Journal(HeldInput input, bool held)
    {
        if (input.IsKey) journal?.SetKey(input.Code, held);
        else journal?.SetButton((MouseButtonKind)input.Code, held);
    }
}
