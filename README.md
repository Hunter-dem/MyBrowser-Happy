# zatmenie

przeglądarka internetowa dla systemu windows z osobnymi profilami i możliwością przenoszenia kart między oknami

celem projektu było zbudowanie interfejsu przeglądarki i opracowanie sposobu zarządzania kartami oraz zapisywania sesji

za wyświetlanie stron odpowiada microsoft edge webview2

aplikacja powstała w języku c# z wykorzystaniem wpf i xaml

językiem interfejsu jest rosyjski

## uruchomienie

do uruchomienia projektu ze źródeł potrzebne są

- windows 10 lub 11 w wersji x64
- dotnet sdk 10
- microsoft edge webview2 runtime
- dostęp do nuget podczas pierwszego pobierania zależności

otwórz terminal w głównym katalogu repozytorium i wykonaj polecenie

```powershell

dotnet run --project browser
```

przy pierwszym uruchomieniu aplikacja tworzy domyślny profil

na ekranie startowym możesz go wybrać lub utworzyć kolejny

## praca z kartami

| czynność | sposób wykonania |
| --- | --- |
| otwarcie nowej karty | `ctrl + t` |
| przywrócenie zamkniętej karty | `ctrl + shift + t` |
| przypięcie karty | kliknij kartę prawym przyciskiem myszy i wybierz pierwszą opcję |
| zmiana kolejności kart | przeciągnij kartę wzdłuż paska |
| wydzielenie okna | przeciągnij jedną z kilku kart poza pasek |
| przeniesienie karty do innego okna | upuść kartę na pasku drugiego okna tego samego profilu |
| otwarcie historii | `ctrl + h` |
| otwarcie zakładek | `ctrl + shift + o` |
| otwarcie dziennika zdarzeń | `ctrl + shift + l` |

## jak działa przeglądarka

### przenoszenie kart

podczas przeciągania karty aplikacja pokazuje podgląd okna i zaznacza miejsce wstawienia karty

po zwolnieniu przycisku myszy aplikacja przenosi istniejący widok webview2 do drugiego okna

dzięki temu nie musi ponownie otwierać adresu strony

### zapisywanie sesji

każdy profil ma własną bazę sqlite z historią przeglądania i zakładkami

przeglądarka zapisuje w niej także kolejność kart oraz informacje o aktywnej karcie i przypiętych kartach

ostatnia opcja w menu głównym zapisuje wszystkie otwarte okna i zamyka przeglądarkę

przycisk x zamyka tylko bieżące okno

po przywróceniu sesji przeglądarka wczytuje aktywną stronę w każdym oknie

pozostałe strony wczytuje dopiero po wybraniu ich kart

### wyszukiwanie i filtrowanie treści

pasek adresu przekazuje zapytania do duckduckgo

skrypt napisany w języku javascript dostosowuje wygląd wyników do ciemnego motywu przeglądarki

filtr reklam korzysta z list easylist i ru adlist

obsługuje część reguł sieciowych i ukrywa wybrane elementy stron

w menu można wyłączyć filtr dla całego profilu lub dodać wyjątek dla bieżącej witryny

źródła list i warunki ich wykorzystania opisuje plik `filters-notice` w katalogu `browser`

## dane lokalne

aplikacja przechowuje profile w katalogu `%localappdata%\zatmenie\userdata` poza repozytorium

dziennik zdarzeń zawiera między innymi nazwy odwiedzanych domen i informacje o błędach

osobne narzędzie `transfer` importuje nazwy lokalnych profili google chrome oraz historię i zakładki

narzędzie nie kopiuje haseł ani plików cookie

uruchomienie przeglądarki nie wymaga importu

na stronie logowania google przeglądarka może podpowiedzieć adresy poczty z odpowiadającego profilu chrome

wybór adresu uzupełnia pole formularza i nie zastępuje logowania

## struktura projektu

| element | zadanie |
| --- | --- |
| `browser` | główna aplikacja oraz zasoby interfejsu |
| `store` | wspólna warstwa dostępu do bazy sqlite |
| `transfer` | opcjonalny import danych z chrome |
| `artwork` | generator ikony aplikacji |
