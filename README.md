# FingerCtrl

<p align="center">
  <img src="docs/icon.png" width="96" alt="FingerCtrl">
  <img src="docs/icon-paused.png" width="96" alt="FingerCtrl — пауза">
</p>

<p align="center">
  <b>Касание датчика отпечатка пальца → правая Ctrl.</b><br>
  Windows 10/11 x64 · без прав администратора · без внешних зависимостей · лицензия MIT
</p>

**Русский** | [English](README.en.md)

FingerCtrl — небольшое приложение для системного трея Windows, которое превращает касание
датчика отпечатка пальца в нажатие **правой Ctrl** — независимо от того, совпал отпечаток
с зарегистрированным или нет.

Разработано и проверено на ноутбуке **HP ENVY x360 Convertible 15-ee0xxx** (HP Envy 15-ee0000ur):
Windows 10 Pro 19045 x64, датчик **ELAN WBF Fingerprint Sensor** (`USB\VID_04F3&PID_0C4C`).

## Проблема

В HP ENVY x360 (и некоторых других моделях) на клавиатуре нет правой Ctrl: её место занимает
кнопка со сканером отпечатка пальца. Владельцы не раз поднимали этот вопрос в сообществе HP:

- [«There is no right side Ctrl key on my Envy x360 laptop»](https://h30434.www3.hp.com/t5/Notebook-Hardware-and-Upgrade-Questions/THere-is-no-right-side-ctrl-key-on-key-on-my-Envy-x360/td-p/7905280) — HP Support Community, тема 7905280;
- [«Right ctrl key»](https://h30434.www3.hp.com/t5/Sprout-by-HP/Right-ctrl-key/td-p/8110852) — «Почему у HP Envy x360 со сканером отпечатка нет правой Ctrl? Это усложняет мне жизнь», тема 8110852;
- [«Change fingerprint-button to right-ctrl-button»](https://h30434.www3.hp.com/t5/Notebook-Software-and-How-To-Questions/Change-fingerprint-button-to-right-ctrl-button/td-p/8515647) — «Можно ли превратить сканер отпечатка в правую Ctrl, которую он заменил?», тема 8515647;
- [«Missing Right CTRL key!»](https://h30434.www3.hp.com/t5/Notebook-Software-and-How-To-Questions/Missing-Right-CTRL-key/td-p/8643226/page/2) — та же проблема на HP Dragonfly G3: сканер отпечатка вместо правой Ctrl, тема 8643226;
- [«HP Envy: use fingerprint scanner as Ctrl key»](https://www.reddit.com/r/Hewlett_Packard/comments/pef8rv/hp_envy_use_fingerprint_scanner_as_ctrl_key/) — обсуждение в r/Hewlett_Packard;
- [«Is the right CTRL key needed for programming? The new HP Envy does not have it…»](https://www.quora.com/Is-the-right-CTRL-key-needed-for-programming-The-new-HP-Envy-does-not-have-it-and-I-wonder-how-useful-it-is-especially-in-VMs-Or-is-there-any-alternative) — вопрос на Quora о том, насколько нужна правая Ctrl и чем её заменить.

FingerCtrl решает эту проблему программно: не требует перепайки клавиатуры и не меняет драйверы —
просто превращает касание датчика в нажатие правой Ctrl.

## Возможности

- Касание датчика → **правая Ctrl** (`VK_RCONTROL`, `0xA3`, скан-код `0x1D`, extended) через `SendInput`.
- Реагирует на **любое касание** сенсора, в том числе незарегистрированным пальцем.
- Три режима: краткое нажатие (`tap`), удержание после касания (`sticky`), переключатель (`toggle`).
- Значок в трее, меню на русском, пауза, автозапуск при входе в Windows.
- Автоматическая пауза при блокировке экрана и уходе в сон, возобновление после пробуждения.
- Один исполняемый файл `FingerCtrl.exe` (~1,1 МБ), без установщика и без внешних зависимостей.
- Не требует прав администратора и не использует сеть.

## Подойдёт ли мой ноутбук?

Приложение использует стандартный Windows Biometric Framework, поэтому шанс есть на любом
ноутбуке с датчиком отпечатка, у которого работает Windows Hello. Проверено на HP ENVY x360
15-ee0xxx; на других моделях (Synaptics, Goodix и т. п.) не тестировалось.

Быстрая проверка за 30 секунд:

```cmd
FingerCtrl.exe --probe 30
```

Во время работы команды несколько раз коснитесь датчика. Если в выводе появились строки
вида `КАСАНИЕ #1: unit=3 reject=0`, значит, сенсор присылает нужные события и FingerCtrl,
скорее всего, заработает. Если касаний нет — пришлите, пожалуйста, вывод `--probe` и модель
ноутбука в issue по шаблону «Совместимость датчика».

## Установка

### Готовый файл (рекомендуется)

1. Скачайте `FingerCtrl-win-x64.zip` со страницы [Releases](../../releases) (или отдельный `FingerCtrl.exe`).
2. Распакуйте архив и запустите `install.cmd`.

Скрипт скопирует программу в `%LOCALAPPDATA%\Programs\FingerCtrl\FingerCtrl.exe`, включит автозапуск
при входе в Windows (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, значение `FingerCtrl`)
и запустит её. В области уведомлений появится значок FingerCtrl.

Можно обойтись и без установки: запустите `FingerCtrl.exe` напрямую; автозапуск включается
в меню значка в трее.

Удаление:

```cmd
uninstall.cmd          :: удалить программу; настройки и журнал остаются
uninstall.cmd --purge  :: удалить всё, включая настройки и журнал
```

### Из исходников

```cmd
build.cmd      :: сборка Release x64 → dist\FingerCtrl.exe
install.cmd    :: установка и автозапуск
```

Либо просто запустите `dist\FingerCtrl.exe` без установки.

## Режимы работы

WinBio сообщает только **момент касания** и не сообщает момент отпускания пальца (одно касание,
в том числе удержание, даёт ровно одно событие). Поэтому режимы такие:

| Режим | Что делает касание | Настройка |
|---|---|---|
| **Краткое нажатие** (`tap`, по умолчанию) | Короткий тап правой Ctrl: keydown → keyup через `tap_hold_ms`. | `tap_hold_ms = 40` |
| **Удержание после касания** (`sticky`) | Нажимает правую Ctrl и отпускает её через `sticky_ms` после последнего касания. Повторное касание продлевает удержание. Удобно для Ctrl+клик, Ctrl+колесо, Ctrl+перетаскивание. | `sticky_ms = 1000` (в меню: 300 мс … 5 с) |
| **Переключатель** (`toggle`) | Первое касание — правая Ctrl нажата, второе — отпущена. Защитное автоснятие через `toggle_timeout_ms`, чтобы Ctrl не «залипла». | `toggle_timeout_ms = 15000` |

Дополнительно: антидребезг `debounce_ms = 60` мс (касания чаще 60 мс игнорируются).
При паузе, блокировке, сне, смене настроек и выходе приложение всегда принудительно отпускает Ctrl.

## Управление (значок в трее)

- **Двойной клик** — пауза / снять паузу.
- **Правая кнопка** — меню:
  - строка состояния (слушает датчик / пауза / экран заблокирован / нет связи);
  - **Режим работы**: краткое нажатие / удержание после касания / переключатель;
  - **Удержание Ctrl**: 300 мс, 500 мс, 1 с, 1,5 с, 2 с, 3 с, 5 с (для режима удержания);
  - **Пауза**;
  - **Запускать при входе в Windows**;
  - **Проверить правую Ctrl** — отправить right Ctrl down+up и показать результат;
  - **Открыть журнал**, **Папка настроек и журнала**;
  - **О программе**, **Выход**.
- Иконка меняется: цветная — активен, серая с жёлтой «паузой» — пауза или нет связи с датчиком.
- Первое касание после запуска сопровождается всплывающей подсказкой «FingerCtrl работает».

## Командная строка

Приложение — GUI (`WinExe`), но для режимов ниже выводит текст в консоль родителя:

| Команда | Что делает |
|---|---|
| `FingerCtrl.exe` | запуск в трее |
| `FingerCtrl.exe --minimized` | запуск в трее без окон и сообщений (используется автозапуском) |
| `FingerCtrl.exe --probe [сек]` | слушать датчик указанное время (по умолчанию 30 с) и печатать события касаний без инъекции клавиш |
| `FingerCtrl.exe --selftest` | самопроверка: логика режимов + реальная отправка правой Ctrl с перехватом хуком клавиатуры |
| `FingerCtrl.exe --selftest --logic` | только логические тесты режимов, без инъекции и хука (используется в CI) |
| `FingerCtrl.exe --exit` | остановить запущенный экземпляр |
| `FingerCtrl.exe --version` | показать версию |
| `FingerCtrl.exe --help` | справка |

## Как это работает

1. `winbio.dll` (Windows Biometric Framework): приложение открывает системную сессию
   (`WINBIO_POOL_SYSTEM`) и регистрирует монитор события **`WINBIO_EVENT_FP_UNCLAIMED`**.
2. Это событие приходит при каждом касании датчика, когда его не запросил другой клиент
   (например, Windows Hello), и **не зависит от результата сравнения отпечатка**.
   Поле `RejectDetail` (плохое качество и т. п.) игнорируется — реакция есть на любое касание.
3. Приложение отправляет правую Ctrl через `SendInput`: `VK_RCONTROL` (`0xA3`), скан-код `0x1D`,
   флаг `KEYEVENTF_EXTENDEDKEY` — это именно **правая** Ctrl, а не левая.
4. При ошибке WinBio монитор автоматически переоткрывает сессию.

## Файлы и настройки

| Что | Где |
|---|---|
| Настройки (INI, можно править вручную) | `%LOCALAPPDATA%\FingerCtrl\config.ini` |
| Журнал (ротация 1 МБ → `fingerctrl.log.1`) | `%LOCALAPPDATA%\FingerCtrl\fingerctrl.log` |
| Установленная программа (после `install.cmd`) | `%LOCALAPPDATA%\Programs\FingerCtrl\FingerCtrl.exe` |
| Автозапуск | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` → `FingerCtrl` |

Пример `config.ini`:

```ini
mode=tap
tap_hold_ms=40
sticky_ms=1000
toggle_timeout_ms=15000
debounce_ms=60
paused=0
notify_first_touch=1
```

Файл настроек читается при запуске; изменения из меню трея сохраняются сразу. После ручной
правки `config.ini` перезапустите приложение (`FingerCtrl.exe --exit`, затем запуск снова).

## Ограничения и нюансы

- **Нет события отпускания пальца.** Режим «держать Ctrl, пока палец на датчике» средствами WinBio
  невозможен; используются `tap`, `sticky` и `toggle`. Для настоящего удержания потребовался бы
  доступ к сырому протоколу датчика (например, через USB-перехват) — исследование отложено.
- **Права администратора.** `SendInput` из обычного процесса не сработает в окне, запущенном
  от администратора (UIPI). Если целевая программа запущена от администратора — запустите FingerCtrl
  тоже от администратора. Манифест намеренно `asInvoker`, чтобы автозапуск не показывал UAC.
- **Windows Hello / экран блокировки / UAC.** Пока датчик занят системой, события `UNCLAIMED`
  не приходят — приложение не вмешивается в аутентификацию. При блокировке и уходе в сон монитор
  останавливается, после разблокировки/пробуждения — возобновляется.
- **Secure-сенсоры.** У проверенного датчика ELAN (`SENSOR|SCP_V1`, subtype `touch`) сырой захват
  `WINBIO_FLAG_RAW` без прав администратора недоступен (`E_ACCESSDENIED`).
- **Только датчики с поддержкой WBF.** Поведение зависит от драйвера и прошивки; swipe-датчики
  и экзотические адаптеры не проверялись.
- **Один экземпляр.** Повторный запуск не создаёт второй значок; `--exit` корректно завершает работу.
- **Windows 11** не проверялась лично (используются те же WinBio и .NET Framework 4.8, что и в Windows 10).

## Приватность и безопасность

- Приложение **не использует сеть**, не содержит телеметрии и не требует прав администратора.
- FingerCtrl **не читает, не хранит и никуда не передаёт отпечатки пальцев**: WinBio используется
  только для уведомления о факте касания (`WINBIO_EVENT_FP_UNCLAIMED`), шаблоны и образы отпечатков
  не запрашиваются.
- В локальный журнал пишутся только время касания, номер устройства, `RejectDetail` и действия
  приложения; журнал и настройки лежат в `%LOCALAPPDATA%\FingerCtrl`.
- Приложение не заменяет и не изменяет драйверы, системные файлы и настройки Windows Hello.

## Проверено

- HP ENVY x360 15-ee0xxx, ELAN WBF Fingerprint Sensor (`USB\VID_04F3&PID_0C4C`), Windows 10 Pro 19045 x64.
- 3 касания → 3 события `WINBIO_EVENT_FP_UNCLAIMED` (`unit=3`, `reject=0`); удержание пальцем ~3 с
  дало одно событие — события отпускания нет.
- `FingerCtrl.exe --selftest`: **10/10 PASS**, в том числе низкоуровневый хук клавиатуры увидел:
  `down: vk=0xA3, scan=0x1D, flags=0x11 (EXT|INJ)`, `up: vk=0xA3, scan=0x1D, flags=0x91 (EXT|INJ|UP)`,
  `extra=0x46435054`.
- Сквозной тест «палец на датчике → приложение в трее → KeySpy»: три касания — три пары
  `RCONTROL DOWN` (INJ, EXT) / `RCONTROL UP` с автоотпусканием.

## Сборка из исходников

Требования: Windows x64, .NET SDK 5.0 или новее (проверено на 5.0.104) и Reference Assemblies
для .NET Framework 4.8 (входят в Visual Studio / Build Tools; отдельно ставится .NET Framework 4.8
Developer Pack). Внешних NuGet-зависимостей нет.

```cmd
build.cmd
dist\FingerCtrl.exe --selftest
```

Либо `dotnet build FingerCtrl.sln -c Release -p:Platform=x64`. Целевая платформа — `net48`, x64:
структуры `INPUT` и `WINBIO_UNIT_SCHEMA` рассчитаны на x64.

## Структура проекта

```
FingerCtrl/
├─ .github/workflows/ci.yml  сборка, логические тесты, Release по тегам v*
├─ build.cmd                 сборка Release x64 → dist\FingerCtrl.exe
├─ install.cmd / uninstall.cmd
├─ CHANGELOG.md / CONTRIBUTING.md / LICENSE / README.en.md
├─ docs/                     иконки для README
├─ src\FingerCtrl\
│  ├─ FingerCtrl.csproj      .NET Framework 4.8, x64, WinForms (без внешних зависимостей)
│  ├─ Program.cs             точка входа, CLI-режимы, single instance, --exit
│  ├─ WinBioMonitor.cs       WinBio: сессия, событие UNCLAIMED, супервизор/переподключение
│  ├─ TouchController.cs     режимы tap/sticky/toggle, таймеры, антидребезг, ReleaseCtrl
│  ├─ Win32KeyEmitter.cs     SendInput правой Ctrl (VK_RCONTROL, scan 0x1D, extended)
│  ├─ TrayAppContext.cs      трей, меню, balloon-подсказки, сон/блокировка, автозапуск
│  ├─ Config.cs              INI-настройки и значения по умолчанию
│  ├─ AppPaths.cs / AppLog.cs / Autostart.cs / AppIcons.cs
│  ├─ SelfTest.cs            --selftest (логика + реальный SendInput и хук)
│  ├─ ProbeMode.cs           --probe
│  ├─ app.manifest           asInvoker, DPI aware, Windows 10
│  └─ Resources\app.ico, app_paused.ico
├─ probe\                    исследовательский WinBio-пробник (см. probe\README.md)
└─ tools\
   ├─ make_icon.py           генерация иконок (Python + Pillow)
   ├─ KeySpy.cs              отладочный просмотрщик клавиш (хук) для сквозных тестов
   └─ build-tools.cmd        сборка tools\KeySpy.exe
```

## Участие и обратная связь

- Проверили на другом ноутбуке или касания не приходят? Создайте issue по шаблону
  «Совместимость датчика» — это поможет другим владельцам.
- Нашли ошибку или хотите что-то улучшить? См. [CONTRIBUTING.md](CONTRIBUTING.md).
- История версий — в [CHANGELOG.md](CHANGELOG.md).

## Идеи для развития

- Определение отпускания пальца (через USB-перехват/анализ трафика датчика) для режима
  «держать Ctrl, пока палец на датчике».
- Настраиваемая клавиша или макрос вместо правой Ctrl, профили под приложения.
- Окно настроек с выбором режима, длительностей и горячей клавиши паузы.
- Проверка и адаптация под другие датчики (Synaptics, Goodix и т. п.).

## Лицензия

[MIT](LICENSE) © FingerCtrl contributors.

Проект не связан с HP, ELAN Microelectronics и Microsoft. Названия устройств и программ
принадлежат их правообладателям.
