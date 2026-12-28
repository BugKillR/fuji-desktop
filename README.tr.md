# Fuji Desktop

[English](README.md)

Fujifilm X ve GFX kameralar için resmî olmayan bir Windows uygulaması. Kameradakileri görün, fotoğraf ve videolara büyük
boyutta bakın, her karenin film simülasyonu ayarlarını inceleyin ve istediklerinizi kabloyla ya da kablosuz olarak
bilgisayara aktarın.

**[Fuji Desktop'ı Windows için indirin](../../releases/latest/download/FujiDesktopSetup.exe)** ve [nasıl kurulacağına](#kurulum) bakın.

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

Windows 11 yüklü bir bilgisayar gerekir. Windows 10'da da çalışması beklenir ama denenmedi.

1. **[Kurulumu indirin](../../releases/latest/download/FujiDesktopSetup.exe)**. FujiDesktopSetup adında tek bir dosyadır, yaklaşık 69 MB.
2. Dosyayı tarayıcınızın indirilenler listesinden ya da **İndirilenler** klasöründen açın.
3. **Install** (kur) düğmesine basıp birkaç saniye bekleyin. Masaüstünde kısayol istemiyorsanız önce kutudaki işareti kaldırın.
   Önerilen klasör çoğu kişi için uygundur. Başka bir yere, örneğin başka bir diske kurmak isterseniz önce **Change** (değiştir) düğmesine basın.
4. **Open Fuji Desktop** (Fuji Desktop'ı aç) düğmesine basın.

<img src="docs/setup.png" width="49%" alt="Kurulumun ilk sayfası, kurulacak klasör, masaüstü kısayolu kutusu ve kurma düğmesiyle"> <img src="docs/setup-done.png" width="49%" alt="Son sayfa, uygulamayı açma düğmesiyle">

Hepsi bu. Ayrıca indirmeniz ya da ayarlamanız gereken bir şey yok.

### Bilgisayarınız uyarı gösterirse

Fuji Desktop yeni bir uygulama ve ücretli bir imzası yok, bu yüzden tarayıcınız ya da Windows onu tanımadığını söyleyebilir.
Yalnızca bu sayfadan indirdiyseniz devam edin.

| Gördüğünüz | Yapmanız gereken |
| --- | --- |
| Edge, dosyanın genellikle indirilmediğini söylüyor | İndirilenler listesinde dosyanın üzerine gelip **…** düğmesine, ardından **Sakla**, **Daha fazla göster** ve **Yine de sakla**'ya basın |
| Mavi bir pencerede "Windows kişisel bilgisayarınızı korudu" yazıyor | **Ek bilgi**'ye, ardından **Yine de çalıştır**'a basın |
| Kurulumda "Windows doesn't allow installing in that folder" yazıyor | Program Files gibi bazı klasörler Windows'a aittir. Başka bir klasör seçin ya da **Reset** ile önerilene dönün |
| Windows, Akıllı Uygulama Denetimi'nin (Smart App Control) uygulamayı engellediğini söylüyor | Windows burada istisna tanımıyor, bu yüzden uygulama şimdilik bu bilgisayara kurulamaz |

### Daha sonra

- **Güncellemek için** uygulama yeni sürüm olduğunu söylediğinde **Update** (güncelle) düğmesine basın. Yeni sürümü indirir, kısa süreliğine
  kapanıp kendiliğinden yeniden açılır. **Later** (sonra) derseniz sol altta **New update** (yeni güncelleme) düğmesi kalır. Süren bir aktarma hiçbir zaman kesilmez.
- **Sürümünüz 0.4.10 ya da daha eskiyse** uygulama güncellemeleri henüz bilmez; bir kez elle güncelleyin: [kurulumu yeniden indirip](../../releases/latest/download/FujiDesktopSetup.exe) açın. Uygulamayı nereye kurduysanız orada bulur. Ayarlarınız ve aktarma geçmişiniz kalır.
- **Başka bir klasöre taşımak için** kurulumu açın, **Change** ile klasörü seçip **Move** (taşı) düğmesine basın.
- **Kaldırmak için** Windows'ta **Ayarlar > Uygulamalar > Yüklü uygulamalar** sayfasını açıp Fuji Desktop'ı bulun. Fotoğraf ve
  videolarınız kalır.
- **Bir video oynamazsa** Microsoft Store'dan *HEVC Video Uzantıları*'nı kurun. Windows bunu yeni kameraların videoları için ister.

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

- **Bakma:** Bir kareye çift tıklayınca büyük açılır. Fare tekerleğini çevirince imlecin olduğu noktaya
  yaklaşır ya da oradan uzaklaşır. Fotoğrafa çift tıklayınca o noktaya yaklaşır, bir daha çift tıklayınca uzaklaşır. Yakınken sürükleyerek fotoğrafta gezersiniz, uzakken sürükleyerek sonraki kareye geçersiniz.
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
| Fare tekerleği | Büyük görünümde yakınlaştırır ve uzaklaştırır |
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

- Hesap, reklam ve takip yoktur. Her şey bilgisayarınızda kalır.
- İnterneti yalnızca güncellemeler için kullanır: açıldığında ve açık kaldığı sürece beş dakikada bir GitHub'a en yeni sürümü sorar. Sizinle ya da
  fotoğraflarınızla ilgili hiçbir şey göndermez. Her web sitesi gibi GitHub da internet adresinizi görür.
- Kabloyla bağlanınca kamerayı yalnızca okuma izniyle açar.
- Kablosuz bağlantıda, kamera fotoğrafları paylaşmadan önce ona birkaç şey göndermesi gerekir: eşleştirme listesinde "Fuji
  Desktop" adlı bir kayıt, Wi-Fi'ını açma isteği ve yalnızca bu bağlantıyla ilgili ayarlar.
- Fotoğraf silen, kameraya dosya gönderen, çekim ayarlarını değiştiren ya da yazılım güncelleyen hiçbir işlevi yoktur.
- Kameranın Wi-Fi şifresi kaydedilmez.

## Kendiniz derleyin

[.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) gerekir.

```powershell
dotnet run --project src/App
```

komutu uygulamayı açar. Kurulum dosyasını oluşturmak için ise şu komut var, bir iki dakika sürer:

```powershell
dotnet msbuild src/Setup/Package.proj
```

Kurulum `dist\FujiDesktopSetup.exe` olarak oluşur. Testler ve kaynak klasörleri [İngilizce sayfada](README.md#build-it-yourself)
anlatılıyor.

## Lisans

[MIT](LICENSE). Kullanılan yazı tipi, simgeler ve yararlanılan projeler [İngilizce sayfada](README.md#credits) yazıyor.
FUJIFILM ile kamera ve film simülasyonu adları FUJIFILM Corporation'ın ticari markalarıdır; burada yalnızca uygulamanın neyle
çalıştığını anlatmak için geçiyor.
