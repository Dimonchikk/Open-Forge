<div align="center">

<img src="https://raw.githubusercontent.com/Dimonchikk/Open-Forge/main/assets/icon.png" width="120" alt="Open Forge">

# Open Forge

**Нейромережі прямо на твоєму ПК — без хмари й підписок.**<br>
Чат, агент, що сам пише й тестує проєкти, порівняння моделей і каталог моделей поверх [Ollama](https://ollama.com).<br>
Один інсталятор: обираєш папку — і програма, моделі й чати лежать в одному місці.<br>
Після завантаження моделі все працює без інтернету — розмови й файли нікуди не потрапляють.

[![Build](https://img.shields.io/github/actions/workflow/status/Dimonchikk/Open-Forge/build.yml?branch=v3-apple&label=Build&logo=github)](https://github.com/Dimonchikk/Open-Forge/actions)
[![Release](https://img.shields.io/github/v/release/Dimonchikk/Open-Forge?label=Release&color=3fb950)](https://github.com/Dimonchikk/Open-Forge/releases/latest)
[![License](https://img.shields.io/badge/License-MIT-3fb950)](LICENSE)
[![Завантажень](https://img.shields.io/github/downloads/Dimonchikk/Open-Forge/total?label=Завантажень&color=3fb950)](https://github.com/Dimonchikk/Open-Forge/releases)
[![Windows](https://img.shields.io/badge/Windows-10%2F11-0078d4)](https://github.com/Dimonchikk/Open-Forge/releases/latest)
[![C#](https://img.shields.io/badge/C%23-.NET%208-512bd4?logo=dotnet&logoColor=white)](#збірка)
[![Розмір](https://img.shields.io/badge/Розмір-~72%20МБ-e5534b)](https://github.com/Dimonchikk/Open-Forge/releases/latest)

### [⬇️ Завантажити останній реліз](https://github.com/Dimonchikk/Open-Forge/releases/latest) · [Встановлення](#встановлення) · [Можливості](#можливості) · [Збірка](#збірка) · [Сайт](https://dimonchikk.github.io/Open-Forge/)

<hr>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/Dimonchikk/Open-Forge/main/docs/img/agent_dark.webp">
  <img src="https://raw.githubusercontent.com/Dimonchikk/Open-Forge/main/docs/img/agent_light.webp" width="860" alt="Open Forge — агент з панеллю «Прогрес»">
</picture>

<sub>Агент сам створює сайт, фотографує результат і показує кроки, файли й модель у бічній панелі</sub>

</div>

## Як це виглядає

<table>
<tr>
<td width="50%" valign="top">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/Dimonchikk/Open-Forge/main/docs/img/chat_dark.webp">
  <img src="https://raw.githubusercontent.com/Dimonchikk/Open-Forge/main/docs/img/chat_light.webp" width="420" alt="Чат">
</picture>

**Чат**<br>
<sub>Думки моделі, код з кнопкою «Копіювати», швидкість у токенах і озвучка відповіді</sub>

</td>
<td width="50%" valign="top">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/Dimonchikk/Open-Forge/main/docs/img/models_dark.webp">
  <img src="https://raw.githubusercontent.com/Dimonchikk/Open-Forge/main/docs/img/models_light.webp" width="420" alt="Каталог моделей">
</picture>

**Каталог моделей**<br>
<sub>134 моделі: сила 1–10, позначка, чи потягне твій ПК, фільтри й розділ Hugging Face</sub>

</td>
</tr>
<tr>
<td width="50%" valign="top">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/Dimonchikk/Open-Forge/main/docs/img/compare_dark.webp">
  <img src="https://raw.githubusercontent.com/Dimonchikk/Open-Forge/main/docs/img/compare_light.webp" width="420" alt="Порівняння">
</picture>

**Порівняння**<br>
<sub>Одне питання — до трьох моделей поруч, зі швидкістю кожної</sub>

</td>
<td width="50%" valign="top">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/Dimonchikk/Open-Forge/main/docs/img/settings_dark.webp">
  <img src="https://raw.githubusercontent.com/Dimonchikk/Open-Forge/main/docs/img/settings_light.webp" width="420" alt="Налаштування">
</picture>

**Налаштування**<br>
<sub>Інструкція для моделі, пам'ять розмови, твій ПК і оновлення</sub>

</td>
</tr>
</table>

<sub>Знімки самі перемикаються між світлою й темною темою разом з темою GitHub.</sub>

## Можливості

### 💬 Розмова
- Чат зі стрімінгом, таблицями, кодом і «Думками моделі» — перемикач «Думати» для моделей, що вміють міркувати
- Фото, скріншоти й файли: PDF, Word, текст і код (кнопка, Ctrl+V або перетягування)
- **Промти** — бібліотека шаблонів зі змінними `{мова}`, `{текст}`; у чаті вставляються через «/»
- **Знання** — підключи папки з документами, і модель шукатиме відповіді в них, показуючи, з якого файлу взяла
- Історія чатів з пошуком і швидкий пошук по всій програмі (Ctrl+K)

### 🤖 Агент («Код»)
- Працює в обраній папці: створює файли, запускає команди й програми
- Сам натискає кнопки у вікнах своїх програм і фотографує кожен крок — тестує, як людина
- Не здає «зразок»: помічає заглушки замість коду й перевіряє, що проєкт запускається
- Три рівні дозволів: «Питати завжди», «Авто» (файли сам, команди й видалення — з твого дозволу) і «Повний доступ»
- Не виходить за межі папки й не чіпає вікна, які були відкриті до нього; «продовжуй» — продовжити з того місця

### 📦 Моделі
- Каталог: чат, код, зображення, міркування, переклад — звичайні й без цензури, сила 1–10 і позначка, чи потягне твій ПК
- Будь-яка модель за назвою з ollama.com або посиланням Hugging Face (`hf.co/…`)
- **Знайти на дисках** — шукає моделі Ollama й файли `.gguf` на C:, D: … (і ті, що ставились без програми) та переносить їх у папку Open Forge
- **Порівняння** — одне питання до трьох моделей поруч, зі швидкістю й часом кожної

### 🖥 ПК і пристрої
- Ollama: встановити, запустити, перезапустити чи зупинити прямо з програми
- **Пристрої** — Android, iPhone, ESP32, Arduino, Raspberry Pi Pico, STM32 з'являються самі; Android можна перезавантажити в Recovery / Fastboot
- Повне видалення з «Налаштувань»: програма, дані, моделі й Ollama — що обереш
- Світла й темна тема, як у Windows

## Встановлення

1. Завантаж `OpenForge-setup.exe` з [останнього релізу](https://github.com/Dimonchikk/Open-Forge/releases/latest) і запусти.
2. Обери папку, де лежатимуть програма, моделі й чати (наприклад, `D:\Open Forge`), і натисни «Встановити». Права адміністратора не потрібні.
3. Якщо Ollama ще немає — програма запропонує встановити її сама.
4. У «Моделях» обери модель із зеленою позначкою (вона швидко працюватиме на твоєму ПК) і натисни «Отримати». Уже завантажені раніше моделі знайде кнопка «Знайти на дисках».

**Вимоги:** Windows 10 або 11 (64-біт). Для моделей 7–9B вистачить 16 ГБ оперативної пам'яті; відеокарта з 8 ГБ і більше робить їх у рази швидшими.

Щоб оновитись, завантаж новий `OpenForge-setup.exe` і запусти: він оновить програму, а моделі й чати залишаться. Що змінилось — у [CHANGES.md](CHANGES.md).

## Збірка

Код — C# / .NET 8 / WPF, гілка [`v3-apple`](https://github.com/Dimonchikk/Open-Forge/tree/v3-apple).

- Локально на Windows з .NET 8 SDK: `./build.ps1` — з'явиться один файл `publish/OpenForge.exe`, якому не потрібен встановлений .NET.
- На GitHub: Actions → «Збирання» → «Run workflow». З номером версії створюється чернетка релізу з `CHANGES.md`.

Попередня версія (WinForms, .NET Framework 4) — у гілці `main`, на Python — у `python-legacy`.

## Ліцензія

[MIT](LICENSE)
