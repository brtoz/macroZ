# MacroZ

Windows 10/11 için hafif makro ve otomatik tıklama uygulaması (.NET 10, WPF).

![MacroZ klavye makrosu ekranı](docs/ekran.png)

## 📥 İndir

[![Windows için indir](https://img.shields.io/github/v/release/brtoz/macroZ?style=for-the-badge&label=Windows%20i%C3%A7in%20indir&labelColor=555555&color=d32f3f)](https://github.com/brtoz/macroZ/releases/latest/download/MacroZ-Setup.exe)

[**En son sürümü indir (EXE)**](https://github.com/brtoz/macroZ/releases/latest/download/MacroZ-Setup.exe) · [Tüm sürümler ve notları](https://github.com/brtoz/macroZ/releases)

- Windows 10 ve 11, 64 bit. Kurmadan kullanmak için [taşınabilir EXE](https://github.com/brtoz/macroZ/releases/latest/download/MacroZ.exe).
- **Yalnızca EXE yeterli:** hesap açmanız, internete bağlanmanız ya da .NET kurmanız gerekmez.
- Kurulum adımları için: [Kurulum](#kurulum).
- Dosyaları yalnızca bu deponun Releases bölümünden indirin. Her sürümün altında dosyaların SHA-256 özeti yazılıdır; başka yerlerden alınan kopyalara güvenmeyin.

## Kurulum

1. `MacroZ-Setup.exe` dosyasını indirip açın.
2. SmartScreen uyarısı çıkarsa **Ek bilgi > Yine de çalıştır** seçeneğine tıklayın. Uyarının nedeni, dosyanın dijital olarak imzalı olmamasıdır.
3. Kurulumu tamamlayın. Yönetici izni gerekmez.
4. MacroZ'yi Başlat menüsünden açın.

Kaldırmak için Windows'ta **Ayarlar > Uygulamalar** bölümünü kullanın.

## Kullanım

| Kısayol | İşlev |
| --- | --- |
| F6 | Başlat / durdur (sürekli oynatma anahtarı) |
| F7 | Durdur |
| F8 | Duraklat / devam et |
| F9 / F10 | Fare kaydını başlat / bitir |
| Ctrl+Alt+F7 | Acil durdurma |

- Kısayollar her pencerede çalışır ve Ayarlar'dan değiştirilebilir.
- F6, **ekranda açık olan** sayfadaki makroyu (ya da Otomatik Tıklayıcı'yı) çalıştırır. Etkin makro sol altta yazar.
- Sürekli modda F6 makroyu durdurulana kadar tekrarlar. Otomatik Tıklayıcı her zaman kendi tekrar ayarını kullanır.
- Klavye makrosunda her tuşun tek bir süresi (ms) vardır. "Basılı tut" ve "bırak" işlemleri Gelişmiş seçeneğindedir.
- **Sağ alta küçült** düğmesi pencereyi saatin yanına gizler; makrolar ve kısayollar çalışmaya devam eder.
- Arayüzdeki Başlat düğmesi, hedef pencereye geçebilmeniz için 3 saniye bekler. Kısayollar beklemez.
- Makrolar ve ayarlar `%AppData%\MacroZ` klasörüne otomatik kaydedilir. Kaldırma işlemi bu klasöre dokunmaz.

## Sınırlar

- Yönetici olarak çalışan oyun ve programlara tuş göndermek için Ayarlar'daki **Yönetici olarak yeniden başlat** düğmesini kullanın.
- EXE dijital olarak imzalı değildir; SmartScreen ilk açılışta uyarı gösterebilir.

## Derleme

.NET SDK 10 veya üzeri gerekir.

```powershell
dotnet test tests/MacroZ.Tests
```

```powershell
.\build\publish.ps1
```

`publish.ps1`, `artifacts` klasörüne `MacroZ-Setup.exe` (kurulum) ve `MacroZ.exe` (taşınabilir) dosyalarını üretir.

Yeni sürüm yayınlamak için `Directory.Build.props` içindeki sürümü artırın ve aynı numarayla bir etiket gönderin (ör. `v1.0.1`). GitHub Actions dosyaları derleyip Releases bölümüne ekler.

Testler gerçek Windows girişi kullanır: yalnızca F13–F24 ile değiştirici tuşlara basar ve imleci kısa süre oynatır.

## Yapı

- `src/MacroZ.Core`: modeller, oynatma motoru, kısayol kuralları, kayıt ve depolama. Arayüze ve Win32'ye bağlı değildir.
- `src/MacroZ.Windows`: SendInput, RegisterHotKey, kancalar, tepsi simgesi.
- `src/MacroZ.App`: WPF arayüzü (MVVM).
- `src/MacroZ.Setup`: kurulum ve kaldırma programı.
- `tests/MacroZ.Tests`: otomatik testler.
