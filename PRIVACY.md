# Privacy Policy — Wolarin Audio

**Effective date:** 2026-12-05  
**Publisher:** Wolarin (`https://wolarin.com`)  
**Repository:** `https://github.com/WolarinAI/wolarin_audio`

## English

**Wolarin Audio does not collect, store, transmit, or sell any personal data.**

- **Zero Telemetry & Analytics:** Wolarin Audio contains no analytics SDKs, crash-reporting trackers, advertising identifiers, or background telemetry.
- **100% Local Processing:**
  - Audio device enumeration, volume control, per-app volume mixing, VU-meter levels, and volume guard rules run exclusively on your PC using Windows Core Audio APIs.
  - Bluetooth headphone battery levels are read locally using Windows SetupAPI (`DEVPKEY_Bluetooth_Battery`).
  - Optional user-configured Audio Profiles inspect running local process names solely on your device to activate/restore your chosen audio profile. Process names never leave your PC.
- **Local Settings Only:** All preferences (aliases, colors, hotkeys, profiles, theme) are stored locally on your machine in `%APPDATA%\WolarinAudio\settings.json`.
- **Network Access:** The Microsoft Store (MSIX) edition makes **zero** external network requests except when you explicitly click an external link (such as `wolarin.com`). The standalone GitHub edition optionally checks the public GitHub Releases API for newer versions when enabled in Settings.
- **Contact:** For privacy questions or support, please open an issue at https://github.com/WolarinAI/wolarin_audio/issues or visit https://wolarin.com.

---

## Русский

**Wolarin Audio не собирает, не хранит, не передаёт и не продаёт никакие персональные данные.**

- **Ноль телеметрии и аналитики:** в приложении нет счётчиков аналитики, рекламных идентификаторов и скрытого сбора статистики.
- **100% локальная работа:**
  - Переключение аудиоустройств, микшер громкости приложений, VU-метр и защита громкости (Volume Cap / Mic Lock) работают исключительно локально через Windows Core Audio API.
  - Заряд батареи Bluetooth-наушников считывается локально через Windows SetupAPI.
  - Автопрофили (если включены пользователем) проверяют имена запущенных процессов только на вашем ПК для автоматического переключения звука — никакие данные не отправляются в сеть.
- **Локальные настройки:** все настройки хранятся только на вашем компьютере в `%APPDATA%\WolarinAudio\settings.json`.
- **Сетевые запросы:** версия из Microsoft Store (MSIX) не выполняет фоновых сетевых запросов (только при явном клике пользователя по внешней ссылке, например `wolarin.com`). Версия с GitHub опционально проверяет наличие обновлений через публичный GitHub Releases API.
- **Контакты:** по вопросам конфиденциальности и поддержки обращайтесь через https://github.com/WolarinAI/wolarin_audio/issues или https://wolarin.com.
