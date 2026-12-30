# Kenar Çubuğu

Windows 10/11 için, ekran kenarına gizlenen kısayol çubuğu. Masaüstü kısayollarını içine sürükleyin; fareyi kenara götürünce çubuk açılır, tıkladığınız program o ekranda başlar.

## Kurulum

[Releases](../../releases) sayfasından `KenarCubugu-Kurulum-x.y.z.exe` dosyasını indirip çalıştırın. Yönetici izni gerekmez. Dosya imzalı olmadığı için Windows ilk açılışta uyarı gösterebilir.

## Özellikler

- Sol, sağ, üst veya alt kenar; tüm ekranlarda ya da seçtiğiniz tek ekranda.
- Yalnızca masaüstü görünürken açılır. O ekranda açık bir program varsa gelmez (menüden değiştirilebilir).
- Kısayol, program, klasör ve web adresi sürükleyip bırakarak ekleme; sürükleyerek sıralama.
- Masaüstündeki tüm kısayolları tek seferde alma.
- Hep tek sıra: önce çubuk uzar, sığmazsa simgeler küçülür.
- Programın yükleme ekranı ve penceresi, tıkladığınız ekrana taşınır.

Yönetici olarak çalışan programların pencereleri taşınamaz.

## Veriler

Kısayollar ve ayarlar `%USERPROFILE%\KenarCubugu` klasöründe durur. Programı kaldırınca silinmezler.

## Derleme

.NET SDK ve [Inno Setup 6](https://jrsoftware.org/isinfo.php) gerekir.

```
dotnet build -c Release
ISCC.exe kurulum.iss
```
