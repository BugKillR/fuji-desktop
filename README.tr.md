# Fuji Desktop

[English](README.md)

Fujifilm X ve GFX kameralar için resmî olmayan bir Windows uygulaması. Kameradakileri görün, fotoğraf ve videolara büyük
boyutta bakın, her karenin film simülasyonu ayarlarını inceleyin ve istediklerinizi kabloyla ya da kablosuz olarak
bilgisayara aktarın.

![Kameradaki kareler gün gün sıralı, seçili olanın film simülasyonu ayarları sağda](docs/shots.png)

Fuji Desktop, Fujifilm tarafından yapılmadı, onaylanmadı ve desteklenmiyor. Uygulamanın arayüzü İngilizcedir.

## Neler yapar?

- Kameradaki kareleri boyutu, biçimi ve film simülasyonuyla birlikte gün gün gösterir
- Fotoğraf ve videoları büyük açar; yakınlaştırabilir, kaydırarak birinden diğerine geçebilirsiniz
- Fotoğrafın bütün ayarlarını gösterir: film simülasyonu, dinamik aralık, gren, beyaz dengesi, ton eğrisi ve diğerleri
- JPEG, RAF, HEIF ve MOV dosyalarını her gün için ayrı bir klasöre aktarır, daha önce aktardıklarınızı hatırlar
- Aktarılan videoları uygulamanın içinde oynatır
- USB kablosuyla, kameranın kendi Wi-Fi ağıyla ve klasör ya da SD kartla çalışır

## Kurulum

Windows 11 yüklü 64 bit bir bilgisayar gerekir. Windows 10'da (sürüm 2004 ve sonrası) da çalışması beklenir ama denenmedi.

1. **[FujiDesktopSetup.exe](../../releases/latest/download/FujiDesktopSetup.exe)** dosyasını indirin, yaklaşık 69 MB.
2. Dosyayı açıp **Install** düğmesine basın. Yönetici izni gerekmez, uygulamanın ihtiyaç duyduğu her şey içindedir.
3. **Fuji Desktop**'ı masaüstünden ya da Başlat menüsünden açın.

![Tek düğmeyle kuran kurulum penceresi](docs/setup.png)

Kurulum imzalı olmadığı için Windows ilk açılışta "Windows kişisel bilgisayarınızı korudu" uyarısını gösterebilir. Dosyayı
bu sayfadan indirdiyseniz **Ek bilgi**'yi, ardından **Yine de çalıştır**'ı seçin. İsterseniz uygulamayı
[kendiniz de derleyebilirsiniz](#kendiniz-derleyin).

Yeni kameraların videolarını oynatmak için Windows'a Microsoft Store'daki *HEVC Video Uzantıları* da gerekir.

**Güncellemek için** [yeni sürümün](../../releases/latest) kurulumunu açın. Ayarlarınız ve aktarma geçmişiniz kalır.

**Kaldırmak için** Windows'ta **Ayarlar > Uygulamalar > Yüklü uygulamalar** sayfasını açın. Fotoğraf ve videolarınız kalır.

### Kurmadan kullanma

[Son sürümdeki](../../releases/latest) **FujiDesktop.exe**, uygulamanın istediğiniz yere koyabileceğiniz 26 MB'lık tek dosyalık
hâlidir. Bunun için .NET 11 Desktop Runtime (x64) gerekir; [Microsoft'un sitesinden](https://dotnet.microsoft.com/download/dotnet/11.0)
ya da şu komutla kurabilirsiniz:

```powershell
winget install Microsoft.DotNet.DesktopRuntime.11
```

Bunu kaldırmak için exe dosyasını ve `%LOCALAPPDATA%\FujiDesktop` klasörünü silin.

## Kabloyla bağlanma

En hızlı yol budur. RAW dosyaları yalnızca bu yolla aktarılır.

1. Kamerada **Network/USB setting > Connection mode** ayarını **USB card reader** yapın.
2. USB kablosunu takıp kamerayı açın.
3. Fuji Desktop'ı açın. Kareleriniz kendiliğinden görünür.

## Kablosuz bağlanma

1. Bilgisayarda Bluetooth ve Wi-Fi'ı açın, USB kablosunu çıkarın, telefonunuzdaki XApp'i kapatın.
2. Uygulamada **Connect wirelessly** düğmesine basın.
3. İlk seferde kameranın Bluetooth tuşunu basılı tutun, **Pairing**'i seçin ve iki ekrandaki kodu karşılaştırın.
4. Kamera sorarsa kamerada **MENU/OK** tuşuna basın.

Bilmekte fayda var:

- Wi-Fi kablodan çok daha yavaştır: X-E5'te 4 MB'lık bir fotoğraf yaklaşık 6 saniye sürer, kabloyla bir saniyeden az.
- Kameralar RAW dosyalarını Wi-Fi üzerinden vermez. 4 GB'tan büyük dosyalar için de kablo gerekir.
- Bağlıyken bilgisayar kameranın Wi-Fi ağındadır, bu yüzden internet kesilebilir. Sonra kendi ağınıza geri dönülür.
- XApp daha sonra kamerayı bulamazsa kamerada **Select pairing destination** altından telefonunuzu seçin.

## Bakma, seçme, aktarma

![Büyük görünümde bir fotoğraf](docs/preview.png)

- **Bakma:** Bir kareye çift tıklayınca büyük açılır. Fotoğrafa çift tıklayınca o noktaya yaklaşır, bir daha çift
  tıklayınca uzaklaşır. Yakınken sürükleyerek fotoğrafta gezersiniz, uzakken sürükleyerek sonraki kareye geçersiniz.
- **Kapatma:** ✕ düğmesine ya da Esc'e basın veya fotoğrafın yanındaki siyah alana tıklayın.
- **Seçme:** Kareleri tek tek işaretleyin ya da **Select day**, **Unselect day** ve **Select all not imported** düğmelerini kullanın.
- **Aktarma:** **Import** düğmesine basın. Sıra ve ilerleme sol alttadır.

![Aktarma sırasında sol alttaki sıra](docs/importing.png)

Dosyalar `Resimler\Fuji Desktop` klasörüne ya da **Change** ile seçtiğiniz klasöre gider. Var olan dosyaların üzerine
hiçbir zaman yazılmaz.

### Tuşlar ve fare

| Tuş | Ne yapar? |
| --- | --- |
| Ok tuşları | Kareler arasında gezer |
| Boşluk | Seçer ya da seçimi kaldırır; büyük görünümde videoyu oynatır |
| Enter | Büyük görünümü açar ya da kapatır |
| Çift tıklama | Büyük görünümü açar, orada yakınlaştırır ve uzaklaştırır |
| Esc, Alt+Sol ya da farenin geri tuşu | Büyük görünümü kapatır |
| Sürükleme ya da iki parmakla kaydırma | Büyük görünümde sonraki veya önceki kareye geçer |
| Ctrl+A | Görünenlerin hepsini seçer |
| Ctrl+tıklama, Shift+tıklama | Bir kare daha ya da bir aralık seçer |
| Orta tuşla tıklayıp fareyi hareket ettirme | Kaydırır; uzaklaştıkça hızlanır, herhangi bir tıklama durdurur |

## Bir şey çalışmazsa

| Gördüğünüz | Yapmanız gereken |
| --- | --- |
| Kamera bağlı ama fotoğraf görünmüyor | Bağlantı modunu USB card reader yapıp **Try again** düğmesine basın |
| Kamera hiç bulunmuyor | Kamerayı kapatıp açın, başka bir USB kablosu deneyin; bazı kablolar yalnızca şarj eder |
| "Import this video to watch it" | Videolar bilgisayara aktarılınca oynar. O zamana kadar ilk karesini görürsünüz |
| "Windows can't play this video here" | Microsoft Store'dan *HEVC Video Uzantıları*'nı kurun |
| Eşleştirme olmuyor | Kamerayı Windows'un Bluetooth ayarlarından, bilgisayarı da kameradan kaldırıp yeniden eşleştirin |

Uygulama `%LOCALAPPDATA%\FujiDesktop\log.txt` dosyasına kayıt tutar. Bir sorun bildirirken eklerseniz önce içine göz atın.

## Denenen kameralar

Şimdilik yalnızca 1.12 yazılımlı bir X-E5. Kabloyla fotoğraflar, RAW dosyaları ve videolar çalışıyor. Kablosuz olarak eşleştirme,
listeleme ve JPEG aktarma çalışıyor; video aktarma henüz denenmedi. Diğer X ve GFX kameralar da çalışabilir. Denerseniz
bir issue açıp nasıl gittiğini yazın.

## Gizlilik ve kameranız

- Hesap, reklam ve takip yoktur; uygulama interneti kullanmaz. Her şey bilgisayarınızda kalır.
- Kabloyla bağlanınca kamerayı yalnızca okuma izniyle açar.
- Kablosuz bağlantıda, kamera fotoğrafları paylaşmadan önce ona birkaç şey göndermesi gerekir: eşleştirme listesinde "Fuji
  Desktop" adlı bir kayıt, Wi-Fi'ını açma isteği ve yalnızca bu bağlantıyla ilgili ayarlar.
- Fotoğraf silen, kameraya dosya gönderen, çekim ayarlarını değiştiren ya da yazılım güncelleyen hiçbir işlevi yoktur.
- Kameranın Wi-Fi şifresi kaydedilmez.

## Kendiniz derleyin

[.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) gerekir.

```powershell
dotnet publish src/App/FujiDesktop.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o dist
```

Uygulama `dist\FujiDesktop.exe` olarak oluşur. Kurulum dosyası içinse şu komut var, bir iki dakika sürer:

```powershell
dotnet msbuild src/Setup/Package.proj
```

Kurulum `dist\FujiDesktopSetup.exe` olarak oluşur. Testler ve kaynak klasörleri [İngilizce sayfada](README.md#build-it-yourself)
anlatılıyor.

## Lisans

[MIT](LICENSE). Kullanılan yazı tipi, simgeler ve yararlanılan projeler [İngilizce sayfada](README.md#credits) yazıyor.
FUJIFILM ile kamera ve film simülasyonu adları FUJIFILM Corporation'ın ticari markalarıdır; burada yalnızca uygulamanın neyle
çalıştığını anlatmak için geçiyor.
