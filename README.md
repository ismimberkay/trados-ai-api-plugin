Trados LLM Provider

Trados Studio 2024 (v18) ve sonrası için LLM tabanlı Translation Provider eklentisi. DeepSeek, OpenAI, Anthropic (Claude) ve OpenAI uyumlu yerel endpoint'ler (LM Studio, Ollama) ile segment çevirisi yapar.

• Hedef: Trados Studio 18.0 ve üzeri (test edilen sürüm: 18.1.4.6694)
• Framework: .NET Framework 4.8, klasik (SDK olmayan) C# proje biçimi
• Paket: tek TradosLlmProvider.sdlplugin
• Durum: 74 birim test, Studio 2024'te kurulu ve çalışır
• Assembly: strong-name imzalı, PublicKeyToken=121b00563e2c9bcf

İçindekiler

1. Özellikler (#özellikler)
2. Gereksinimler (#gereksinimler)
3. Hızlı başlangıç (#hızlı-başlangıç)
4. Build ve paketleme (#build-ve-paketleme)
5. Kurulum ve kaldırma (#kurulum-ve-kaldırma)
6. Studio içinde kullanım (#studio-içinde-kullanım)
7. Sağlayıcılar ve varsayılanlar (#sağlayıcılar-ve-varsayılanlar)
8. Ayarlar (#ayarlar)
9. Mimari (#mimari)
10. Proje yapısı (#proje-yapısı)
11. Testler (#testler)
12. Sorun giderme (#sorun-giderme)
13. Tanılama betikleri (#tanılama-betikleri)
14. Güvenlik ve gizlilik (#güvenlik-ve-gizlilik)
15. Geliştirme kuralları (#geliştirme-kuralları)
16. Bilinen sınırlar (#bilinen-sınırlar)
17. Sürümleme ve yayın (#sürümleme-ve-yayın)

Özellikler

Alan	Açıklama
Çoklu sağlayıcı	DeepSeek, OpenAI (Responses API), Anthropic (Messages API), Özel OpenAI uyumlu endpoint
Modern ayar ekranı	WPF (MVVM + RelayCommand), WinForms ElementHost içinde barındırılır; açık/koyu tema sözlükleri
Güvenli anahtar saklama	Windows DPAPI (ProtectedData, CurrentUser), sağlayıcı başına ayrı şifreli dosya
Tag koruma	Inline tag'ler ⟦TAG_0001⟧ yer tutucularına çevrilir, yanıtta bütünlük doğrulanır, bozuksa bir kez yeniden denenir
Bağlam	Toplu çeviride komşu segmentler prompt'a eklenir (ayarlanabilir sayı)
Terminoloji	kaynak=hedef satırlarından oluşan terim listesi, yalnızca segmentte geçen terimler prompt'a eklenir
Önbellek	Kaynak metin + dil çifti + model + prompt anahtarlı, thread-safe LRU, sağlayıcı düzeyinde paylaşılır
Batch	Tag içermeyen segmentleri tek istekte numaralı liste olarak gönderme (varsayılan kapalı)
Çıktı temizleme	Model yanıtındaki tırnak, Çeviri: / Translation: öneki ve kod bloğu işaretleri temizlenir
Hata yönetimi	401/403 yeniden denenmez; 429 ve 5xx için üstel backoff ve Retry-After desteği; sağlayıcıya özel Türkçe mesajlar
Bağımlılıksız JSON	System.Web.Script.Serialization.JavaScriptSerializer kullanılır; Newtonsoft.Json paketlenmez, Studio'nun kendi sürümüyle çakışma riski yoktur

Gereksinimler

• Windows
• Trados Studio 2024 (Studio18) kurulu
• Visual Studio 2022 veya üzeri, ".NET desktop development" iş yükü
• .NET SDK (yalnızca dotnet test için)
• TradosLlmProvider.snk strong-name anahtarı (repo içinde, TradosLlmProvider\TradosLlmProvider.snk)

Ortam değişkeni

SDK referansları Studio yoluna gömülü değildir; TRADOS_STUDIO18_DIR üzerinden çözülür.

[Environment]::SetEnvironmentVariable(
    "TRADOS_STUDIO18_DIR",
    "C:\Program Files (x86)\Trados\Trados Studio\Studio18",
    "User")

Değişkeni ayarladıktan sonra yeni bir PowerShell penceresi aç. Tanımsızsa veya klasörde Sdl.Core.PluginFramework.dll yoksa build ValidateTradosStudioDir hedefinde anlaşılır bir hatayla durur.

Hızlı başlangıç

cd C:\dev\trados-ai-api-plugin
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\BuildPlugin.ps1 -Configuration Debug -RunTests -CleanInstall

Bu tek komut: solution'ı yeniden derler, 74 testi çalıştırır, .sdlplugin üretir, manifesti doğrular, eski kurulumu temizler ve paketi Studio'nun eklenti klasörüne kopyalar. Studio kapalı olmalıdır.

Beklenen son satırlar:

Created package: ...\bin\Debug\TradosLlmProvider.sdlplugin
Verified PluginPackage manifest: Trados LLM Provider v1.0.0.0
Installed package to: ...\Trados\Trados Studio\18\Plugins\Packages\TradosLlmProvider.sdlplugin

Build ve paketleme

Önemli: WPF XAML, dotnet build ile derlenmez

Proje WPF XAML içerir ve tam .NET Framework MSBuild gerektirir. dotnet build veya dotnet test doğrudan çalıştırıldığında RequireFullFrameworkMSBuild hedefi açıklayıcı bir hata verir. Doğru sıra:

msbuild TradosLlmProvider.sln /restore /t:Rebuild /p:Configuration=Debug
dotnet test .\TradosLlmProvider.Tests\TradosLlmProvider.Tests.csproj --no-build --configuration Debug

msbuild komutu için Developer PowerShell for VS penceresi kullan.

BuildPlugin.ps1 parametreleri

Parametre	Etki
-Configuration Debug\	Release	Build yapılandırması (varsayılan Debug)
-RunTests	Build sonrası testleri --no-build ile çalıştırır
-Install	Paketi eklenti klasörüne kopyalar (Studio kapalı olmalı)
-CleanInstall	Önce eski paketi ve tüm Unpacked kalıntılarını siler, sonra kurar
-Uninstall	Paketi ve unpacked klasörleri siler; API anahtarlarına dokunmaz

Betiğin yaptığı adımlar

1. TRADOS_STUDIO18_DIR doğrulanır.
2. MSBuild vswhere ile bulunur.
3. Solution rebuild edilir.
4. İsteğe bağlı testler çalıştırılır.
5. Derlenen DLL'in strong-name token'ı okunur; imzasızsa build durdurulur.
6. TradosLlmProvider.plugin.xml içindeki kendi assembly kimliği, gerçek PublicKeyToken ile yeniden yazılır ve çıktı klasörüne kopyalanır.
7. PluginResources.resx derlenip TradosLlmProvider.plugin.resources üretilir.
8. Studio'nun kendi PackageSupport API'siyle manifest doğrulanır (TradosStudio 18.0.0.0 için IsValid).
9. .sdlplugin paketi oluşturulur, kapatılır ve tekrar açılarak doğrulanır.
10. İstenirse temiz kurulum yapılır.

Paket içeriği

pluginpackage.manifest.xml
TradosLlmProvider.dll
TradosLlmProvider.plugin.xml
TradosLlmProvider.plugin.resources

RWS SDK DLL'leri pakete kopyalanmaz (<Private>False</Private>); Studio kendi sürümlerini yükler.

Kurulum ve kaldırma

Yollar

Paket:     %APPDATA%\Trados\Trados Studio\18\Plugins\Packages\TradosLlmProvider.sdlplugin
Unpacked:  %APPDATA%\Trados\Trados Studio\18\Plugins\Unpacked\TradosLlmProvider
Anahtarlar: %LOCALAPPDATA%\TradosLlmProvider\*.dpapi

Studio, Packages altındaki paketi açılışta Unpacked altına açar. Bu klasör doğrudan elle düzenlenmemelidir.

Elle kurulum

.sdlplugin dosyasına çift tıklayıp RWS AppStore Integration yükleyicisini kullanabilir veya dosyayı Packages klasörüne kopyalayabilirsin. Her iki durumda da Studio kapalı olmalıdır.

Kaldırma

powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\BuildPlugin.ps1 -Uninstall

API anahtarları korunur. Tamamen silmek için %LOCALAPPDATA%\TradosLlmProvider klasörünü kaldır.

Studio içinde kullanım

1. Studio'yu aç, File > Options > Plug-ins altında Trados LLM Provider'ın etkin olduğunu doğrula.
2. Bir proje aç veya oluştur.
3. Project Settings > Language Pairs > All Language Pairs > Translation Memory and Automated Translation.
4. Use > Trados LLM Provider seç.
5. Açılan ayar penceresinde sağlayıcıyı seç, API anahtarını gir, Bağlantıyı Test Et ile doğrula, Kaydet.
6. Editörde segmentleri çevir veya Batch Tasks > Pre-translate Files çalıştır.

Sağlayıcılar ve varsayılanlar

Sağlayıcı	Endpoint	Varsayılan model	Anahtar	Notlar
DeepSeek	https://api.deepseek.com/chat/completions	deepseek-flash	Zorunlu	OpenAI uyumlu Chat Completions; thinking modu kapatılabilir
OpenAI	https://api.openai.com/v1/responses	gpt-6.2-astra	Zorunlu	Responses API; instructions, input, max_output_tokens, store=false
Claude	https://api.anthropic.com/v1/messages	claude-sonnet-5-5	Zorunlu	x-api-key + anthropic-version: 2026-10-21; ayrı system alanı; max_tokens zorunlu (boşsa 4096)
Özel (OpenAI uyumlu)	http://localhost:1234/v1/chat/completions	local-model	İsteğe bağlı	LM Studio / Ollama; http:// ve boş anahtar kabul edilir, thinking alanı gönderilmez

Önerilen model listeleri yalnızca açılır listedeki öneridir; model adı alanı serbest metindir ve istediğin kimliği yazabilirsin. Barındırılan üç sağlayıcıda HTTPS zorunludur, yalnızca Özel sağlayıcıda düz HTTP'ye izin verilir.

Ayarlar

Ayar penceresi kart düzeninde altı bölümden oluşur.

Sağlayıcı
Dört sağlayıcı arasında geçiş. Sağlayıcı değiştiğinde base URL, model listesi ve varsayılan model o sağlayıcıya göre güncellenir; o sağlayıcının kayıtlı anahtarı yüklenir.

API anahtarı
Maskeli giriş, göster/gizle düğmesi. Özel sağlayıcıda boş bırakılabilir.

Bağlantı ayarları
Model (düzenlenebilir açılır liste) ve base URL. Geçersiz URL'de alanın altında kırmızı hata metni çıkar.

Parametreler
Temperature (0–2 kaydırıcı), Max Tokens, zaman aşımı (saniye) ve yalnızca DeepSeek'te görünen "Thinking modunu devre dışı bırak" kutusu.

Prompt şablonu
Serbest metin şablon. Desteklenen değişkenler:

Değişken	Anlamı
{sourceLang}	Kaynak dil
{targetLang}	Hedef dil
{text}	Çevrilecek metin
{context}	Komşu segmentler (bağlam sayısı 0 ise boş)
{glossary}	Kaynak metinde geçen terim çiftleri

Şablon en az {text} içermek zorundadır. "Varsayılana sıfırla" düğmesi orijinal şablonu geri yükler.

Kalite
Terim listesi (kaynak=hedef, her satır bir terim), bağlam segment sayısı (0–10), bellek içi önbellek anahtarı, batch modu ve batch boyutu (2–50).

Doğrulama kuralları

Alan	Kural
API anahtarı	Barındırılan sağlayıcılarda boş olamaz
Endpoint	Geçerli mutlak URL; Özel dışında HTTPS zorunlu
Model	Boş olamaz
Temperature	0 ile 2 arası
Max Tokens	Boş veya pozitif tam sayı
Zaman aşımı	Pozitif saniye değeri
Prompt şablonu	{text} içermeli
Bağlam segmenti	0–10
Batch boyutu	2–50

Ayarların saklanması

Ayarlar Studio'nun provider state mekanizmasıyla saklanır. Provider URI'si sağlayıcıya göre ayrışır (tradosllm://deepseek, tradosllm://openai, tradosllm://anthropic, tradosllm://custom). API anahtarı URI'ye veya state'e düz metin olarak yazılmaz; DPAPI ile şifrelenip ayrı dosyada tutulur ve URI yalnızca referans görevi görür.

Mimari

Studio
  └─ LlmTranslationProviderFactory          ITranslationProviderFactory
       └─ LlmTranslationProvider            ITranslationProvider
            └─ LlmTranslationProviderLanguageDirection
                 └─ TranslationPipeline
                      ├─ TagPlaceholderCodec        tag kodlama/geri yükleme
                      ├─ GlossaryFormatter          terim seçimi
                      ├─ ContextFormatter           komşu segment metni
                      ├─ TranslationMemoryCache     LRU önbellek
                      ├─ TagRetryCoordinator        tag bozulursa tek yeniden deneme
                      ├─ BatchTranslationCodec      numaralı liste / JSON yanıt
                      ├─ TranslationOutputCleaner   yanıt temizleme
                      └─ IChatTranslationClient
                           ├─ DeepSeekChatTranslationClient
                           ├─ OpenAiResponsesTranslationClient
                           ├─ AnthropicMessagesTranslationClient
                           └─ OpenAiCompatibleChatCompletionsClient

  └─ LlmTranslationProviderWinFormsUI       ITranslationProviderWinFormsUI
       └─ SettingsWindow (WinForms Form)
            └─ ElementHost
                 └─ SettingsView (WPF UserControl)
                      └─ SettingsViewModel

Akış

1. Studio bir segment için SearchSegment / SearchSegments çağırır.
2. Segment elemanları Text ve Tag olarak ayrıştırılır; tag'ler yer tutucuya çevrilir.
3. Önbellekte eşleşme varsa doğrudan döner.
4. Prompt oluşturulur: system prompt + glossary + bağlam + kaynak metin.
5. Sağlayıcı istemcisi HTTP isteğini gönderir; 429/5xx'te backoff ile yeniden denenir.
6. Yanıt temizlenir, tag bütünlüğü doğrulanır; bozuksa bir kez açık talimatla yeniden denenir.
7. Yer tutucular gerçek Tag nesneleriyle değiştirilip hedef segment kurulur.
8. Sonuç önbelleğe yazılır ve SearchResults olarak Studio'ya döner.

Ortak HTTP davranışı

Tüm istemciler JsonChatTranslationClientBase üzerinden çalışır: tek paylaşılan HttpClient, TLS 1.2+, ayarlanabilir timeout, CancellationToken desteği. Kalıcı hatalar (400, 401, 402, 403, 404) NonRetryableHttpRequestException ile tek denemede sonlanır; 429 ve 5xx üstel backoff ve Retry-After başlığına uyarak yeniden denenir.

Proje yapısı

TradosLlmProvider/
  Clients/
    ChatTranslationClientFactory.cs    sağlayıcıya göre istemci üretimi
    LlmClients.cs                      ortak taban + OpenAI/Anthropic/Custom istemcileri
    ProviderErrorDescriber.cs          sağlayıcıya özel Türkçe hata metinleri
  Configuration/
    LlmProviderKind.cs                 enum + descriptor + varsayılanlar
    ProviderSettings.cs                ayar modeli, URI serileştirme, DPAPI store, validator
  DeepSeek/
    DeepSeekChatTranslationClient.cs   IChatTranslationClient arayüzleri + DeepSeek istemcisi
  Provider/
    LlmTranslationProvider.cs
    LlmTranslationProviderFactory.cs
    LlmTranslationProviderLanguageDirection.cs
  Quality/
    PromptSupport.cs                   glossary, bağlam, batch kodlayıcı
    TagPlaceholderCodec.cs
    TagRetryCoordinator.cs
    TranslationPipeline.cs
    TranslationQuality.cs              çıktı temizleyici, önbellek anahtarı, LRU önbellek
  UI/
    LlmTranslationProviderWinFormsUI.cs
    SettingsWindow.cs                  WinForms host + ElementHost
    SettingsView.xaml[.cs]             WPF arayüz
    SettingsViewModel.cs               MVVM mantığı, IDataErrorInfo, indexer hata metinleri
    RelayCommand.cs
    ValueConverters.cs
    Themes/ThemeLight.xaml, ThemeDark.xaml
  pluginpackage.manifest.xml
  TradosLlmProvider.plugin.xml
  PluginResources.resx
  TradosLlmProvider.snk

TradosLlmProvider.Tests/               xUnit, net48, 74 test
docs/compatibility-and-release.md      uyumluluk, yayın ve manuel test rehberi
BuildPlugin.ps1                        build, test, paketleme, kurulum, kaldırma
DiagnosePlugin.ps1                     kurulum ve paket tanılama
CompareExtensions.ps1                  plugin.xml karşılaştırma
ProbePluginLoad.ps1                    assembly ve tip yükleme probu
ProbeTypeResolution.ps1                Studio benzeri tip çözümleme probu
CollectPluginEvidence.ps1              toplu kanıt dökümü

Testler

74 xUnit testi, gerçek ağ erişimi olmadan çalışır. HTTP çağrıları RecordingHttpMessageHandler ile taklit edilir.

Test dosyası	Kapsam
DeepSeekChatTranslationClientTests	İstek gövdesi, Bearer başlığı, 401'de tek deneme, 429'da yeniden deneme, max_tokens
OpenAiResponsesClientTests	instructions / input / max_output_tokens, output_text ayrıştırma, hata davranışı
AnthropicMessagesClientTests	x-api-key, anthropic-version, ayrı system, çoklu text bloğu birleştirme
ChatTranslationClientFactoryTests	Sağlayıcıya göre doğru istemci, Custom'da boş anahtar ve thinking yokluğu
LlmProviderKindTests	Varsayılanlar, HTTPS kuralları, URI ayrışması, state round-trip
ProviderSettingsTests	Tüm ayar alanlarının serileştirilmesi ve doğrulama kuralları
TagPlaceholderCodecTests	Kodlama, geri yükleme, eksik ve sırası bozuk tag reddi
TagRetryCoordinatorTests	Tek yeniden deneme, ikinci bozuk yanıtta hata
TranslationQualityTests	Çıktı temizleme, önbellek anahtarı ayrışması
BatchAndGlossaryTests	Numaralı batch, JSON ayrıştırma, sayı uyuşmazlığı, terim seçimi, bağlam
TranslationPipelineTests	Uçtan uca boru hattı: önbellek, glossary, bağlam, tag, batch
SettingsViewModel*Tests	Doğrulama mesajları, sağlayıcı geçişi, anahtar koruma, kalite alanları
EnumToBooleanConverterTests	RadioButton enum bağlama
ProviderErrorDescriberTests	Sağlayıcıya özel Türkçe hata metinleri
PackagingAndCompatibilityTests	Manifest minversion, maxversion yokluğu, sürüm eşitliği, build betiği ve doküman kontrolü

Çalıştırma:

msbuild TradosLlmProvider.sln /restore /t:Rebuild /p:Configuration=Debug
dotnet test .\TradosLlmProvider.Tests\TradosLlmProvider.Tests.csproj --no-build --configuration Debug

xUnit1030 uyarıları (ConfigureAwait(false)) bilinçli olarak bırakılmıştır; derlemeyi veya testleri etkilemez.

Sorun giderme

Eklenti Plug-ins listesinde var ama Translation Provider menüsünde yok

En sık görülen kök neden: assembly strong-name imzalı değil veya plugin.xml içindeki PublicKeyToken gerçek assembly ile uyuşmuyor. Studio'nun DefaultPluginTypeLoader bileşeni extension tipini çözemediğinde logda şu satır görülür:

Sdl.Core.PluginFramework.PluginFrameworkException: Cannot load Third Party plug-in:
TradosLlmProvider.UI.LlmTranslationProviderWinFormsUI, TradosLlmProvider, Version=1.0.0.0, ...

Çözüm bu repoda kalıcı hale getirildi:

• Proje SignAssembly=true ve TradosLlmProvider.snk ile imzalanır.
• BuildPlugin.ps1 derlenen DLL'in token'ını okur, imzasızsa build'i durdurur.
• plugin.xml içindeki kendi assembly kimliği her build'de gerçek token ile yeniden yazılır; PublicKeyToken=null kalırsa paketleme hata verir.

TradosLlmProvider.snk dosyasını değiştirirsen token değişir; temiz kurulum yapıp Studio'yu yeniden başlat.

error MSB4019: Microsoft.WinFX.targets was not found

dotnet build veya dotnet test doğrudan çalıştırılmış. Visual Studio MSBuild kullan:

msbuild TradosLlmProvider.sln /restore /t:Rebuild /p:Configuration=Debug

running scripts is disabled on this system

PowerShell Execution Policy. Sistem ayarını değiştirmeden tek seferlik çalıştır:

powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\BuildPlugin.ps1 -Configuration Debug -RunTests -CleanInstall

TRADOS_STUDIO18_DIR environment variable is not defined

Ortam değişkenini ayarla ve yeni bir PowerShell penceresi aç.

Trados Studio is running

Build betiği açık Studio'ya kurulum yapmaz. Studio'yu tamamen kapat (görev yöneticisinde SDLTradosStudio.exe kalmamalı).

Ayarlar kayboluyor veya yanlış sağlayıcıya yazılıyor

Her sağlayıcının anahtarı ayrı dosyadadır. Sorun sürerse %LOCALAPPDATA%\TradosLlmProvider klasöründeki .dpapi dosyalarını silip anahtarları yeniden gir. DPAPI anahtarları Windows kullanıcısına bağlıdır; başka kullanıcı hesabında veya başka makinede çözülemez.

Tag hatası alıyorum

Model tag yer tutucularını bozduğunda bir kez yeniden denenir. Sürekli oluyorsa: daha güçlü bir model seç, batch modunu kapat, prompt şablonunda yer tutucuları değiştirmemesi gerektiğini vurgula.

Studio log dosyaları

%APPDATA%\Trados\Trados Studio\Studio18\logs\

TradosLlmProvider, PluginFrameworkException, TypeLoadException, FileNotFoundException anahtar kelimelerini ara.

Tanılama betikleri

Hepsi salt okunurdur, Studio kapalıyken çalıştırılmalıdır.

Betik	Ne gösterir
DiagnosePlugin.ps1	Paket ve unpacked klasörlerinin varlığı, paket içeriği, assembly kimlikleri, log eşleşmeleri
CompareExtensions.ps1	Bizim plugin.xml ile çalışan referans eklentilerin plugin.xml dosyalarını yan yana
ProbePluginLoad.ps1	DLL'in assembly referansları ve dışa açık tipleri; eksik bağımlılık var mı
ProbeTypeResolution.ps1	Studio'nunkine benzeyen tip çözümleme senaryoları ve ilk yükleme hatası
CollectPluginEvidence.ps1	Tüm kanıtı _diag klasörüne döker

Örnek:

powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\DiagnosePlugin.ps1

Güvenlik ve gizlilik

• Çevrilen segment metni seçilen üçüncü taraf API'ye gönderilir. Ayar ekranında bu durum açıkça belirtilir ve aktif sağlayıcının adı gösterilir.
• API anahtarları Windows DPAPI (CurrentUser kapsamı) ile şifrelenir; %LOCALAPPDATA%\TradosLlmProvider altında sağlayıcı başına ayrı dosyada tutulur.
• Anahtar provider URI'sine, Studio state'ine veya log'a yazılmaz.
• Anahtar kodda gömülü değildir.
• Gizli veri içeren projelerde Özel (OpenAI uyumlu) sağlayıcı ile yerel bir model (LM Studio, Ollama) kullanılabilir; bu durumda metin makineden çıkmaz.

Geliştirme kuralları

• Kodda yorum satırı yok. Yeni yazılan veya değiştirilen satırlarda //, /* */ ve XML doc kullanılmaz. Mevcut eski yorumlara dokunulmaz.
• SDK imzaları uydurulmaz. Emin olunmayan Trados SDK sınıfı, namespace veya metot imzası için önce Object Browser veya ILSpy ile doğrulama yapılır.
• Test önce yazılır. Yeni davranış için önce başarısız test, sonra implementasyon.
• Studio yolu koda gömülmez. Yalnızca TRADOS_STUDIO18_DIR üzerinden çözülür.
• SDK DLL'leri paketlenmez. Tüm RWS referanslarında <Private>False</Private>.
• Sürüm dört yerde eşit tutulur: AssemblyVersion, AssemblyFileVersion, plugin.xml version, pluginpackage.manifest.xml Version. PackagingAndCompatibilityTests bunu doğrular.

Bilinen sınırlar

1. Bağlam yalnızca toplu çeviride çalışır. SearchSegment tek segment alır ve Translation Provider API'si komşu segmentlere erişim vermez. Bağlam, SearchSegments ile gelen dizideki komşulardan üretilir; editörde tek segment çevirirken boştur.
2. Tema algılama Windows ayarına bağlıdır. Studio'nun kendi temasını okuyan belgelenmiş bir SDK API'si bulunamadı; açık/koyu seçimi Windows'un AppsUseLightTheme değerine göre yapılır. Studio koyu, Windows açık temadayken pencere açık görünür.
3. Batch modunda önbellek kullanılmaz. Önbellek yalnızca tek segment akışında devrededir.
4. Tag bozulduğunda düz metne düşme seçeneği yoktur. İkinci denemede de bozuksa hata gösterilir.
5. OpenAI ve Anthropic istemcilerinde temperature gönderilmez. Akıl yürütme modellerinin bu alanı reddetme ihtimaline karşı bilinçli olarak atlanmıştır.
6. Model öneri listeleri zamanla eskiyebilir. Model adı alanı serbest metindir; güncel kimliği sağlayıcı dokümanından girebilirsin.

Sürümleme ve yayın

Şema: MAJOR.MINOR.PATCH.BUILD

Bileşen	Ne zaman artar
MAJOR	Studio adapter veya state formatı kırıcı şekilde değişirse
MINOR	Yeni sağlayıcı, yeni kalite özelliği veya UI genişlemesi
PATCH	Hata düzeltmeleri
BUILD	CI veya manuel paket numarası

Manifestte minversion="18.0" sabittir ve maxversion bilinçli olarak yoktur; böylece aynı paket Studio 2024 ve sonrasında denenebilir. Yeni bir Studio ana sürümü çıktığında temiz kurulumla manuel doğrulama yapılmalıdır.

Ayrıntılı uyumluluk stratejisi, ileri sürüm risk listesi, manuel test kontrol listesi ve RWS AppStore hazırlık adımları için docs/compatibility-and-release.md dosyasına bak.

Sonraki adımlar

1. Release yapılandırmasıyla paket üret ve temiz bir Studio 2024 kurulumunda doğrula.
2. Dört sağlayıcıyla da uçtan uca çeviri testini docs/compatibility-and-release.md içindeki manuel listeye göre tamamla.
3. Tag'li gerçek bir belgeyle biçim koruma regresyonunu çalıştır.
4. Studio koyu temada arayüz okunabilirliğini kontrol et ve gerekirse tema algılamayı iyileştir.
5. RWS AppStore başvurusu için ekran görüntüleri, lisans metni ve gizlilik notunu hazırla.
