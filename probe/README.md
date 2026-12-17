# probe — исследовательский WinBio-пробник

Небольшая консольная программа, с помощью которой исследовалось поведение датчика отпечатка
HP ENVY x360 15-ee0xxx (ELAN WBF Fingerprint Sensor, `USB\VID_04F3&PID_0C4C`) перед написанием
FingerCtrl. В само приложение не входит.

Что умеет:

- открывает системную WinBio-сессию (`WINBIO_POOL_SYSTEM`, `WINBIO_FLAG_DEFAULT`);
- регистрирует монитор событий `WINBIO_EVENT_FP_UNCLAIMED` (или `UNCLAIMED_IDENTIFY` с аргументом `identify`)
  и печатает каждое событие с временем, `unit` и `reject`;
- с аргументом `capture` дополнительно пытается открыть RAW-сессию и вызвать `WinBioCaptureSample`
  в фоновом потоке (на secure-сенсоре `SCP_V1` это возвращает «отказано в доступе» без прав администратора).

## Сборка и запуск

```cmd
csc /nologo /platform:x64 /out:probe.exe Program.cs
probe.exe 30
probe.exe 30 capture
probe.exe 30 capture identify
```

`csc` — компилятор C# из состава .NET Framework:
`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`.

## Что было выяснено

- Каждое касание (в том числе удержание пальца) даёт ровно одно событие `WINBIO_EVENT_FP_UNCLAIMED`;
  события отпускания пальца WinBio не присылает.
- Регистрация маски `UNCLAIMED | UNCLAIMED_IDENTIFY` возвращает `E_INVALIDARG` (`0x80070057`),
  поэтому регистрируется ровно одна маска.
- `WINBIO_UNIT_SCHEMA` (x64): 5 × `uint` (20 байт) + 5 × `WCHAR[256]` (512 байт каждый) + `ULONG` version (8 байт) = 2588 байт.
- `WINBIO_EVENT`: `Type` @0; `UNCLAIMED`: `UnitId` @4, `RejectDetail` @8;
  `UNCLAIMED_IDENTIFY`: `UnitId` @4, `Identity` @8 (76 байт), `SubFactor` @84, `RejectDetail` @88;
  `ERROR`: `ErrorCode` @4. Указатель `winbioEvent` нужно освобождать через `WinBioFree`.
- После `WinBioRegisterEventMonitor` нельзя вызывать другие WinBio-функции на той же сессии.

Логи и `probe.exe` в репозиторий не попадают (см. `.gitignore`).
