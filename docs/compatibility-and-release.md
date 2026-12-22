# Trados LLM Provider Uyumluluk ve Yayın Rehberi

## Kısa özet

Trados LLM Provider, yalnızca Trados Studio 2024'e özel değildir; Studio 18 (`18.0+`) / `.NET Framework 4.8` altyapısını paylaşan sürümler için tek `.sdlplugin` paketi olarak derlenir. Şu an yalnızca **Trados Studio 2024 (`18.1.4.6694`)** üzerinde test edilmiştir; aynı altyapıyı kullanan diğer sürümlerde de çalışması beklenir ancak henüz test edilmemiştir. Paket kendi içine RWS SDK DLL'lerini koymaz; bu sayede Studio güncellendiğinde Studio'nun kendi yüklediği DLL'ler kullanılır.

Manifestte ürün sınırı `minversion="18.0"` olarak tutulur ve üst sınır yazılmaz. Bu, Studio 18 öncesi sürümleri dışarıda bırakır ve aynı altyapıyı paylaşan sonraki Studio sürümleri için gereksiz bir kapatma yapmaz. Üst sınır davranışı Studio içinde ayrıca doğrulanmalıdır: yeni Studio sürümü çıktığında paketi temiz kurulumla yükle, eklenti listesinde göründüğünü ve provider ekleme akışının açıldığını kontrol et.

## Uyumluluk stratejisi

- Hedef framework: `.NET Framework 4.8`.
- Hedef Studio SDK: Studio 18 (`18.0+`; yalnızca Trados Studio 2024 üzerinde test edildi).
- SDK referansları: öncelikle `$(TRADOS_STUDIO18_DIR)` üzerinden alınır; tanımlı değilse varsayılan `C:\Program Files (x86)\Trados\Trados Studio\Studio18` yoluna geri döner.
- RWS DLL'leri pakete kopyalanmaz: proje dosyasında SDK referansları için `Copy Local = false` karşılığı `<Private>False</Private>` kullanılır.
- Studio18 yolunu koda gömme: üretim C# kodunda sabit Studio18 yolu yoktur; proje dosyaları ve build betikleri `TRADOS_STUDIO18_DIR` ortam değişkenini varsayılan `C:\Program Files (x86)\Trados\Trados Studio\Studio18` yolunun üzerine yazmak için kullanır.
- Paket içeriği: yalnızca `TradosLlmProvider.dll`, `TradosLlmProvider.plugin.xml` ve `TradosLlmProvider.plugin.resources` eklenir.
- Üçüncü taraf JSON bağımlılığı: Newtonsoft.Json paketlenmez; üretim kodu `System.Web.Script.Serialization.JavaScriptSerializer` kullanır.

## Manifest politikası

`pluginpackage.manifest.xml` içinde beklenen ürün satırı:

```xml
<RequiredProduct name="TradosStudio" minversion="18.0" />
```

Bu satırda `maxversion` bilinçli olarak yoktur. Amaç, Studio 18 (`18.0+`) ile aynı altyapıyı paylaşan sürümlerde de aynı paketin çalışabilmesidir (henüz yalnızca Trados Studio 2024 üzerinde test edilmiştir). RWS eklenti yükleyicisinin üst sınır olmayan paketleri gelecekteki ana sürümlerde nasıl ele alacağını kesin garanti sayma; yeni Studio sürümü çıktığında manuel doğrulama yapılmalıdır.

`TradosLlmProvider.plugin.xml`, provider factory, WinForms UI ve Editor Ribbon (`LlmEditorRibbonGroup`, `ToggleLlmTranslationAction`, `RetranslateActiveSegmentAction`) extension kayıtlarını aynı assembly sürümüyle tutmalıdır. `AssemblyInfo.cs`, `.plugin.xml` ve `pluginpackage.manifest.xml` sürümleri birbirinden ayrılmamalıdır.

## Kullanılan SDK API yüzeyleri

Aşağıdaki alanlar ileri sürüm risk listesinde izlenmelidir:

| Alan | Kullanım | Risk |
|---|---|---|
| `Sdl.Core.PluginFramework` | Plugin kaydı ve paket desteği | Manifest/extension yükleme davranışı değişebilir |
| `Sdl.LanguagePlatform.TranslationMemoryApi.ITranslationProviderFactory` | Provider oluşturma | Arayüz imzaları değişirse adapter gerekir |
| `ITranslationProvider` | Provider metadata, durum, state | Yeni zorunlu üyeler eklenebilir |
| `ITranslationProviderLanguageDirection` | Segment çeviri akışı | Segment arama yöntemlerinin davranışı değişebilir |
| `ITranslationProviderWinFormsUI` | Ayar ekranı entegrasyonu | Dialog owner ve credential store davranışı değişebilir |
| `Sdl.LanguagePlatform.Core.Segment` | Segment, text ve tag işleme | Tag nesne modeli değişirse tag koruma katmanı uyarlanır |
| `Sdl.LanguagePlatform.TranslationMemory.SearchResults` | Çeviri sonucu döndürme | Skor/origin metadata alanları değişebilir |
| `Sdl.Desktop.IntegrationApi` / `Sdl.TranslationStudioAutomation.IntegrationApi` | Editor Home sekmesi Ribbon grubu ve `LLM: ON/OFF` + `Re-translate` aksiyonları | `EditorController` ve `AbstractViewControllerAction` imzaları değişebilir |

## Gelecekteki kırılma riskleri

1. Trados Studio gelecekte .NET Framework dışı bir çalışma zamanına geçerse mevcut plugin assembly doğrudan yüklenmeyebilir.
2. Translation Provider API imzaları değişirse Studio 18'e karşı derlenen tek assembly yeterli olmayabilir.
3. WPF `ElementHost` WinForms host içinde tema veya DPI sorunları çıkarabilir.
4. Segment tag modeli değişirse tag placeholder geri yükleme mantığı güncellenmelidir.
5. API sağlayıcıları endpoint, model adı veya JSON şeması değiştirebilir.

Bu riskler ortaya çıkarsa önerilen çözüm iki katmanlı mimaridir:

- Paylaşılan çekirdek: HTTP client'lar, prompt, cache, glossary, tag placeholder, ayar serileştirme.
- Studio sürümüne özel ince katman: `ITranslationProvider*` uygulamaları ve UI host.

Bu sayede Studio 18 için mevcut katman korunur, yeni Studio runtime için yalnızca adapter proje eklenir.

## Build komutları

Tam derleme, `.sdlplugin` paketleme ve test akışı (önerilen):

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\BuildPlugin.ps1 -Configuration Debug -RunTests
```

Manuel debug build ve test (temiz klonda `PackagingAndCompatibilityTests` için `TradosLlmProvider.sdlplugin` oluşması adına önce en az bir kez `.\BuildPlugin.ps1 -Configuration Debug` çalıştır):

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\BuildPlugin.ps1 -Configuration Debug
msbuild TradosLlmProvider.sln /restore /t:Rebuild /p:Configuration=Debug
dotnet test .\TradosLlmProvider.Tests\TradosLlmProvider.Tests.csproj --no-build --configuration Debug
```

Tek komutla temiz kurulum:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\BuildPlugin.ps1 -Configuration Debug -RunTests -CleanInstall
```

Kaldırma:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\BuildPlugin.ps1 -Uninstall
```

## Kurulum ve kaldırma yolları

Paket kurulum yolu:

```text
%APPDATA%\Trados\Trados Studio\18\Plugins\Packages\TradosLlmProvider.sdlplugin
```

Studio'nun açılışta paketi açabileceği yerler (Roaming ve Local profil dizinleri; `BuildPlugin.ps1` her ikisini de temizler):

```text
%APPDATA%\Trados\Trados Studio\18\Plugins\Unpacked\TradosLlmProvider
%LOCALAPPDATA%\Trados\Trados Studio\18\Plugins\Unpacked\TradosLlmProvider
```

API anahtarlarının ve Özel (Custom) endpoint yerel onay işaretçilerinin DPAPI ile şifreli yerel kopyaları:

```text
%LOCALAPPDATA%\TradosLlmProvider\deepseek-apikey.dpapi
%LOCALAPPDATA%\TradosLlmProvider\openai-apikey.dpapi
%LOCALAPPDATA%\TradosLlmProvider\anthropic-apikey.dpapi
%LOCALAPPDATA%\TradosLlmProvider\custom-<SHA256-origin-prefix>-apikey.dpapi
%LOCALAPPDATA%\TradosLlmProvider\custom-<SHA256-origin-prefix>-trusted.dpapi
```

Proje açılışında `.sdlproj` dosyasından yüklenen Özel (Custom) endpoint'ler için yerel köken (origin) onayı kontrol edilir; kullanıcı endpoint'i Ayarlar ekranında kaydettiğinde ilgili `custom-<SHA256-origin-prefix>-trusted.dpapi` dosyası otomatik olarak oluşturulur. Bu sayede güvenilmeyen proje dosyalarının segmentleri onaysız bir uç noktaya göndermesi engellenir.

Kaldırma komutu plugin paketini ve unpacked klasörlerini siler. API anahtarlarını ve onay dosyalarını silmez; kullanıcı isterse `%LOCALAPPDATA%\TradosLlmProvider` klasörünü ve Studio kimlik bilgisi deposundaki (credential store) kayıtları ayrıca silebilir.

### İlk açılış uyarısı ("Unsigned Trados Studio Plug-in Found")

`TradosLlmProvider.dll` derlemesi güçlü adla (`TradosLlmProvider.snk`, `PublicKeyToken=121b00563e2c9bcf`) imzalıdır, ancak `.sdlplugin` paketi RWS AppStore yerine doğrudan GitHub üzerinden dağıtıldığı için RWS AppStore paket imzası taşımaz. Bu nedenle Trados Studio ilk açılışta *"Unsigned Trados Studio Plug-in Found"* uyarısını gösterir; eklentinin yüklenmesi için **Yes** seçeneğiyle onaylanmalıdır.

## Manuel test kontrol listesi

### Kurulum

- Trados Studio kapalı.
- `BuildPlugin.ps1 -Configuration Debug -RunTests -CleanInstall` başarılı.
- Paket `%APPDATA%\Trados\Trados Studio\18\Plugins\Packages` altında var.
- Studio ilk açılışta *"Unsigned Trados Studio Plug-in Found"* uyarısını gösterdiğinde **Yes** ile onaylanıyor ve hata vermeden açılıyor.
- Eklenti, yüklü eklentiler listesinde görünüyor.

### Sağlayıcı ekleme

- Project Settings > Language Pairs > Translation Memory and Automated Translation > Use… akışında provider görünüyor.
- Ayar penceresi açılıyor.
- DeepSeek, OpenAI, Claude ve Özel seçenekleri aktif.
- Sağlayıcı değişince endpoint ve model listesi değişiyor.
- Özel sağlayıcıda boş API anahtarı kabul ediliyor.

### Ayarların kalıcılığı

- Her sağlayıcı için ayrı API anahtarı gir.
- Studio'yu kapatıp aç.
- Provider ayarlarını yeniden aç.
- DeepSeek, OpenAI ve Claude anahtarları kendi sağlayıcılarında duruyor.
- Anahtarlar URI içinde düz metin olarak görünmüyor.

### Çeviri

- DeepSeek ile kısa bir segment çevir.
- OpenAI ile kısa bir segment çevir.
- Claude ile kısa bir segment çevir.
- LM Studio veya Ollama açıksa Özel sağlayıcıyı `http://localhost` endpoint ile dene.
- Yanıt yalnızca çeviri metni olmalı; açıklama, markdown ve tırnak olmamalı.

### Tag koruma

- Kalın tag içeren bir Word belgesini aç.
- İtalik tag içeren bir segment çevir.
- Placeholder veya link içeren segment çevir.
- Hedef segmentte tag'ler eksiksiz ve aynı sırada olmalı.
- Studio tag doğrulaması hata vermemeli.

### Önbellek, glossary ve batch

- Aynı segmenti iki kez çevir; ikinci deneme daha hızlı dönmeli.
- Glossary alanına `car=araba` ekle ve segmentte `car` geçen çeviriyi dene.
- Batch açıkken tag'siz belgede pre-translate çalıştır.
- Tag'li belgede batch otomatik tek segment moduna düşmeli.
- Batch yanıt sayısı segment sayısıyla eşleşmezse pipeline batch'i hata vermeden otomatik olarak tek segment çevirisine geri dönmeli (fallback).

### Hata durumları

- Yanlış API anahtarı: 401 mesajı kullanıcıya anlaşılır dönmeli ve tekrar deneme yapılmamalı.
- Kota/rate limit: 429 mesajı dönmeli, Retry-After varsa buna uyulmalı.
- Ağ yok: bağlantı hatası Studio'yu çökertmemeli.
- Yerel endpoint kapalı: Özel sağlayıcı mesajında LM Studio veya Ollama kontrolü yer almalı.
- Studio kapatılıp açıldığında provider hâlâ projede durmalı.

## Yeni Studio sürümü çıktığında doğrulama yöntemi

1. Yeni Studio sürümünü ayrı test makinesinde kur.
2. Aynı `.sdlplugin` dosyasını temiz kur.
3. Studio açılışında plugin yükleme hatası var mı kontrol et.
4. Provider ekleme ekranını aç.
5. Ayar ekranını aç, kaydet ve yeniden aç.
6. DeepSeek ile tek segment çevir.
7. Tag'li belgeyle tag koruma testini çalıştır.
8. Eski Studio 2024 kurulumunda aynı paketle regresyon testi yap.
9. Hata varsa önce SDK assembly binding/log kayıtlarını, sonra `ITranslationProvider*` imza farklarını kontrol et.

## Sürüm numaralandırma

Önerilen şema: `MAJOR.MINOR.PATCH.BUILD`.

- `MAJOR`: Studio adapter veya state formatı kırıcı değişirse artar.
- `MINOR`: yeni sağlayıcı, yeni kalite özelliği veya UI genişlemesi eklenirse artar.
- `PATCH`: hata düzeltmeleri.
- `BUILD`: CI veya manuel paket numarası.

Aynı sürüm dört yerde eşit tutulmalıdır:

- `Properties\AssemblyInfo.cs` içindeki `AssemblyVersion`
- `Properties\AssemblyInfo.cs` içindeki `AssemblyFileVersion`
- `TradosLlmProvider.plugin.xml` içindeki `version`
- `pluginpackage.manifest.xml` içindeki `Version`

### Ön Sürüm (Pre-Release) Kuralı

Ara sürümler veya büyük mimari/refactor değişiklikleri içeren paketler, `Latest` olarak yayınlanmadan önce GitHub üzerinde **Pre-release** olarak etiketlenip yayınlanmalıdır (ör. `v1.3.0-rc.1` veya `v1.3.0-beta.1`). Bu sırada dört dosyadaki sayısal derleme/manifest sürümleri (`MAJOR.MINOR.PATCH.BUILD`, ör. `1.3.0.0`) birbirine eşit tutulur; gerçek Studio oturumunda doğrulandıktan sonra kararlı etiket (`v1.3.0`) `Latest` olarak yayınlanır. Sürüm notları için [`docs/release-notes-template.md`](release-notes-template.md) şablonu kullanılır.

## RWS AppStore hazırlık notları

RWS AppStore'a yükleme öncesi kısa kontrol:

- Release build alın.
- Debug sembolleri pakete eklenmediğini doğrula.
- Paket temiz Studio 2024 kurulumunda çalışıyor.
- Üçüncü taraf API'ye metin gönderildiği UI'da açıkça belirtiliyor.
- API anahtarları düz metin dosyada, URI'de veya log'da görünmüyor.
- Kullanım açıklaması, gizlilik notu, destek e-postası ve sürüm notu hazır.
- Ekran görüntüleri: provider ekleme, ayar ekranı, başarılı test bağlantısı, çeviri sonucu.
- Lisans ve üçüncü taraf bağımlılık listesi hazır.

## Bitiş kriteri

Bu aşama, temiz Studio 2024 kurulumunda aşağıdaki üç koşul sağlandığında tamamlanmış kabul edilir:

1. Paket kuruluyor ve Studio hata vermeden açılıyor.
2. DeepSeek, OpenAI, Claude ve Özel sağlayıcılarla ayar ekranı açılıyor; en az üç barındırılan sağlayıcıyla ayrı ayrı test çevirisi yapılabiliyor.
3. Tag'li gerçek belge çevirisinde biçim ve placeholder'lar bozulmuyor.
