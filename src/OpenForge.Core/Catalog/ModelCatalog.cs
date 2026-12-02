// Open Forge — каталог моделей (134). Кожен Id — справжня назва для «ollama pull» (перевірено на ollama.com, листопад 2026).
// SizeGb — розмір завантаження; під час роботи модель займає приблизно SizeGb + 1 ГБ (пам'ять розмови).
// Моделі без цензури — Dolphin (офіційна бібліотека) і «abliterated» від huihui_ai (з ваг прибрано відмови).
namespace OpenForge.Core.Catalog;

public static class ModelCatalog
{
    static CatalogModel M(string id, string name, Purpose purpose, double size, string desc, bool uncensored, bool moe, string tags) => new()
    {
        Id = id,
        Name = name,
        Purpose = purpose,
        SizeGb = size,
        Description = desc,
        Uncensored = uncensored,
        Moe = moe,
        Tags = tags.Length == 0 ? [] : tags.Split(','),
    };

    /// <summary>Модель-файл з Hugging Face: id — коротка назва в Ollama, file — назва .gguf у репозиторії.</summary>
    static CatalogModel H(string id, string name, string repo, string file, long bytes, string desc, bool uncensored, string tags) => new()
    {
        Id = id,
        Name = name,
        Purpose = Purpose.Code,
        SizeGb = Math.Round(bytes / 1e9, 1),
        Description = desc,
        Uncensored = uncensored,
        Moe = false,
        Tags = tags.Split(','),
        GgufUrl = "https://huggingface.co/" + repo + "/resolve/main/" + file,
        GgufBytes = bytes,
    };

    const string NeoRepo = "DavidAU/Qwen3.8-27B-TURBO-Fable-Cold-Fusion-735-882-Heretic-Uncensored-NEO-CODER-MAX-MTP-GGUF";
    const string NeoFile = "Qwen3.8-27B-TurboFCFusion-735-882-Here-Uncen-NEO-CODER-MAX-";

    public static readonly IReadOnlyList<CatalogModel> All =
    [
        // ── Hugging Face: Qwen 3.8 27B NEO Coder Max від DavidAU (розміри — з файлів репозиторію) ──
        H("neo-coder-max:27b-iq2_m", "NEO Coder Max 27B · IQ2_M", NeoRepo, NeoFile + "IQ2_M.gguf", 11673303648L, "Qwen 3.8 27B без цензури від DavidAU для коду. Найсильніше стиснення: найменша, але помітно гірша якість.", true, "думає,інструменти,код"),
        H("neo-coder-max:27b-iq3_m", "NEO Coder Max 27B · IQ3_M", NeoRepo, NeoFile + "IQ3_M.gguf", 14080727648L, "Qwen 3.8 27B без цензури від DavidAU для коду. Легка версія з нормальною якістю.", true, "думає,інструменти,код"),
        H("neo-coder-max:27b-iq4_xs", "NEO Coder Max 27B · IQ4_XS", NeoRepo, NeoFile + "IQ4_XS.gguf", 16582359648L, "Qwen 3.8 27B без цензури від DavidAU для коду. Добра якість, трохи менша за Q4_K_M.", true, "думає,інструменти,код"),
        H("neo-coder-max:27b-q4_k_m", "NEO Coder Max 27B · Q4_K_M", NeoRepo, NeoFile + "Q4_K_M.gguf", 18047253088L, "Qwen 3.8 27B без цензури від DavidAU для коду. Звичайний вибір: добра якість і розумний розмір.", true, "думає,інструменти,код"),
        H("neo-coder-max:27b-q5_k_m", "NEO Coder Max 27B · Q5_K_M", NeoRepo, NeoFile + "Q5_K_M.gguf", 20730952288L, "Qwen 3.8 27B без цензури від DavidAU для коду. Дуже добра якість.", true, "думає,інструменти,код"),
        H("neo-coder-max:27b-q6_k", "NEO Coder Max 27B · Q6_K", NeoRepo, NeoFile + "Q6_K.gguf", 23582382688L, "Qwen 3.8 27B без цензури від DavidAU для коду. Майже без втрат якості.", true, "думає,інструменти,код"),
        H("neo-coder-max:27b-q8_0", "NEO Coder Max 27B · Q8_0", NeoRepo, NeoFile + "Q8_0.gguf", 29787699808L, "Qwen 3.8 27B без цензури від DavidAU для коду. Повна якість, найбільший файл.", true, "думає,інструменти,код"),
        M("qwen3:8b", "Qwen 3 8B", Purpose.Chat, 5.2, "Сильна мультимовна модель, добре знає українську. Вміє «подумати» перед відповіддю.", false, false, "думає,інструменти"),
        M("qwen3.5:9b", "Qwen 3.5 9B", Purpose.Chat, 7.6, "Нове покоління Qwen: розуміє картинки, думає, працює з інструментами.", false, false, "думає,зір,інструменти,код"),
        M("llama3.1:8b", "Llama 3.1 8B", Purpose.Chat, 4.9, "Класика від Meta. Надійна для щоденних питань і текстів.", false, false, "інструменти"),
        M("gemma4:12b", "Gemma 4 12B", Purpose.Chat, 8.0, "Свіжа модель Google: міркування, код, картинки. Дуже якісні відповіді.", false, false, "думає,зір,інструменти,код"),
        M("gemma4:e4b", "Gemma 4 E4B", Purpose.Chat, 9.5, "Компактна Gemma 4 з підтримкою зображень і аудіо.", false, false, "зір,аудіо"),
        M("gemma3:12b", "Gemma 3 12B", Purpose.Chat, 8.2, "Попереднє покоління Gemma — розумна й стабільна, розуміє картинки.", false, false, "зір"),
        M("qwen3:14b", "Qwen 3 14B", Purpose.Chat, 9.3, "Старша Qwen 3: помітно розумніша за 8B, але потребує більше пам'яті.", false, false, "думає,інструменти"),
        M("gpt-oss:20b", "GPT-OSS 20B", Purpose.Chat, 14.0, "Відкрита модель від OpenAI. MoE — працює швидше, ніж очікуєш від 20B.", false, true, "думає,інструменти,код"),
        M("mistral-small3.2:24b", "Mistral Small 3.2 24B", Purpose.Chat, 15.0, "Європейська модель Mistral: чітко виконує інструкції, розуміє картинки.", false, false, "зір,інструменти,код"),
        M("qwen3.6:35b", "Qwen 3.6 35B", Purpose.Chat, 23.0, "Флагман Qwen для агентів і коду. MoE — активна лише мала частина параметрів.", false, true, "думає,зір,інструменти,код"),
        M("dolphin3:8b", "Dolphin 3.0 8B", Purpose.Chat, 4.9, "Llama 3.1 без цензури від Cognitive Computations. Слухняна і пряма.", true, false, ""),
        M("huihui_ai/qwen3-abliterated:8b", "Qwen 3 8B Abliterated", Purpose.Chat, 5.0, "Qwen 3 з вимкненими відмовами. Найкращий баланс розуму й розміру.", true, false, "думає"),
        M("huihui_ai/qwen3.5-abliterated:9b", "Qwen 3.5 9B Abliterated", Purpose.Chat, 6.6, "Нова Qwen 3.5 без обмежень, з розумінням зображень.", true, false, "думає,зір,код"),
        M("huihui_ai/gemma-4-abliterated:12b", "Gemma 4 12B Abliterated", Purpose.Chat, 7.6, "Gemma 4 без цензури — найпопулярніша abliterated-модель.", true, false, "думає,зір,код"),
        M("huihui_ai/qwen3-abliterated:14b", "Qwen 3 14B Abliterated", Purpose.Chat, 9.0, "Старша Qwen 3 без обмежень.", true, false, "думає"),
        M("huihui_ai/gpt-oss-abliterated:20b", "GPT-OSS 20B Abliterated", Purpose.Chat, 14.0, "Модель OpenAI без вбудованих відмов. MoE.", true, true, "думає,код"),
        M("huihui_ai/Qwen3.6-abliterated:35b", "Qwen 3.6 35B Abliterated", Purpose.Chat, 24.0, "Флагман Qwen 3.6 без цензури. MoE.", true, true, "думає,код"),
        M("dolphin-llama3:8b", "Dolphin Llama 3 8B", Purpose.Chat, 4.7, "Перевірена часом Dolphin на Llama 3.", true, false, ""),
        M("dolphin-mistral:7b", "Dolphin Mistral 7B", Purpose.Chat, 4.1, "Легка Dolphin на базі Mistral 7B.", true, false, ""),
        M("llama2-uncensored:7b", "Llama 2 Uncensored 7B", Purpose.Chat, 3.8, "Стара, але відома модель без цензури.", true, false, ""),
        M("qwen2.5-coder:7b", "Qwen 2.5 Coder 7B", Purpose.Code, 4.7, "Найкращий кодер свого розміру. Python, JS, C#, SQL і ще 90 мов.", false, false, "інструменти"),
        M("qwen2.5-coder:14b", "Qwen 2.5 Coder 14B", Purpose.Code, 9.0, "Старший кодер: краще тримає великий контекст проєкту.", false, false, "інструменти"),
        M("qwen3-coder:30b", "Qwen 3 Coder 30B", Purpose.Code, 19.0, "Агентний кодер для великих задач. MoE — на 8 ГБ VRAM + RAM іде нормально.", false, true, "інструменти"),
        M("deepseek-coder-v2:16b", "DeepSeek Coder V2 16B", Purpose.Code, 8.9, "MoE-кодер від DeepSeek: швидкий для свого розміру.", false, true, ""),
        M("devstral-small-2:24b", "Devstral Small 2 24B", Purpose.Code, 15.0, "Агент для програмування від Mistral: сам читає й править файли.", false, false, "зір,інструменти"),
        M("huihui_ai/qwen2.5-coder-abliterate:7b", "Qwen 2.5 Coder 7B Abliterated", Purpose.Code, 4.7, "Кодер без відмов — напише будь-який скрипт.", true, false, ""),
        M("huihui_ai/qwen2.5-coder-abliterate:14b", "Qwen 2.5 Coder 14B Abliterated", Purpose.Code, 9.0, "Старший кодер без цензури.", true, false, ""),
        M("huihui_ai/qwen3-coder-abliterated:30b", "Qwen 3 Coder 30B Abliterated", Purpose.Code, 19.0, "Найсильніший локальний кодер без обмежень. MoE.", true, true, ""),
        M("dolphincoder:7b", "DolphinCoder 7B", Purpose.Code, 4.2, "Кодер без цензури на основі StarCoder2.", true, false, ""),
        M("deepseek-r1:8b", "DeepSeek R1 8B", Purpose.Reasoning, 5.2, "Думає крок за кроком — для математики, логіки, задач.", false, false, "думає,інструменти"),
        M("deepseek-r1:14b", "DeepSeek R1 14B", Purpose.Reasoning, 9.0, "Старша R1: глибші міркування.", false, false, "думає,інструменти"),
        M("qwen3:30b", "Qwen 3 30B", Purpose.Reasoning, 19.0, "Потужна модель з режимом мислення. MoE — швидка для свого розміру.", false, true, "думає,інструменти"),
        M("phi4-reasoning:14b", "Phi-4 Reasoning 14B", Purpose.Reasoning, 11.0, "Microsoft: сильна в математиці й науці.", false, false, "думає"),
        M("magistral:24b", "Magistral 24B", Purpose.Reasoning, 14.0, "Мислячa модель Mistral, добре пояснює хід думок.", false, false, "думає,інструменти"),
        M("qwq:32b", "QwQ 32B", Purpose.Reasoning, 20.0, "Важкий «мислитель» від Qwen. Повільно, але дуже ретельно.", false, false, "думає"),
        M("huihui_ai/deepseek-r1-abliterated:8b", "DeepSeek R1 8B Abliterated", Purpose.Reasoning, 5.0, "R1 без цензури: міркує на будь-яку тему.", true, false, "думає"),
        M("huihui_ai/deepseek-r1-abliterated:14b", "DeepSeek R1 14B Abliterated", Purpose.Reasoning, 9.0, "Старша R1 без цензури.", true, false, "думає"),
        M("huihui_ai/qwen3-abliterated:30b", "Qwen 3 30B Abliterated", Purpose.Reasoning, 19.0, "Qwen 3 30B з мисленням і без відмов. MoE.", true, true, "думає"),
        M("huihui_ai/qwq-abliterated:32b", "QwQ 32B Abliterated", Purpose.Reasoning, 20.0, "QwQ без цензури.", true, false, "думає"),
        M("translategemma:4b", "TranslateGemma 4B", Purpose.Translation, 3.3, "Google, спеціально для перекладу: 55 мов, включно з українською.", false, false, ""),
        M("translategemma:12b", "TranslateGemma 12B", Purpose.Translation, 8.1, "Старша TranslateGemma — точніший переклад складних текстів.", false, false, ""),
        M("aya-expanse:8b", "Aya Expanse 8B", Purpose.Translation, 5.1, "Cohere: 23 мови, природний стиль.", false, false, "інструменти"),
        M("qwen2.5:7b", "Qwen 2.5 7B", Purpose.Translation, 4.7, "Універсальна мультимовна модель, добре перекладає.", false, false, "інструменти"),
        M("huihui_ai/hy-mt1.5-abliterated:7b", "Hunyuan MT 1.5 7B Abliterated", Purpose.Translation, 4.6, "Модель перекладу Tencent без цензури — перекладе будь-який текст.", true, false, ""),
        M("huihui_ai/aya-expanse-abliterated:8b", "Aya Expanse 8B Abliterated", Purpose.Translation, 5.1, "Aya без відмов, 23 мови.", true, false, ""),
        M("huihui_ai/qwen2.5-abliterate:7b", "Qwen 2.5 7B Abliterated", Purpose.Translation, 4.7, "Мультимовна Qwen 2.5 без цензури.", true, false, ""),
        M("qwen3:4b", "Qwen 3 4B", Purpose.Small, 2.5, "Маленька, але дуже розумна. Летить навіть на слабкому ПК.", false, false, "думає,інструменти"),
        M("qwen3:1.7b", "Qwen 3 1.7B", Purpose.Small, 1.4, "Миттєві відповіді на прості питання.", false, false, "думає"),
        M("llama3.2:3b", "Llama 3.2 3B", Purpose.Small, 2.0, "Мала Llama — швидка і проста.", false, false, "інструменти"),
        M("phi4-mini:3.8b", "Phi-4 Mini 3.8B", Purpose.Small, 2.5, "Microsoft: мала модель з логікою.", false, false, "інструменти"),
        M("gemma3:1b", "Gemma 3 1B", Purpose.Small, 0.8, "Крихітна Gemma — працює навіть без відеокарти.", false, false, ""),
        M("qwen3.5:2b", "Qwen 3.5 2B", Purpose.Small, 3.1, "Мала Qwen 3.5 з розумінням картинок.", false, false, "зір"),
        M("huihui_ai/qwen3-abliterated:4b", "Qwen 3 4B Abliterated", Purpose.Small, 2.5, "Швидка мала модель без цензури.", true, false, "думає"),
        M("huihui_ai/qwen3.5-abliterated:4B", "Qwen 3.5 4B Abliterated", Purpose.Small, 3.3, "Мала Qwen 3.5 без цензури.", true, false, ""),
        M("huihui_ai/llama3.2-abliterate:3b", "Llama 3.2 3B Abliterated", Purpose.Small, 2.0, "Мала Llama без відмов.", true, false, ""),
        M("huihui_ai/qwen3-abliterated:1.7b", "Qwen 3 1.7B Abliterated", Purpose.Small, 1.1, "Найменша без цензури.", true, false, ""),
        M("dolphin-phi:2.7b", "Dolphin Phi 2.7B", Purpose.Small, 1.6, "Крихітна Dolphin.", true, false, ""),
        // ── додано у 2.3 (перевірено на ollama.com, листопад 2026) ──
        // Чат
        M("mistral:7b", "Mistral 7B", Purpose.Chat, 4.4, "Класика від Mistral AI: швидка, проста, добре тримає розмову.", false, false, "інструменти"),
        M("mistral-nemo:12b", "Mistral Nemo 12B", Purpose.Chat, 7.1, "Mistral і NVIDIA: довгий контекст, добре з європейськими мовами.", false, false, "інструменти"),
        M("phi4:14b", "Phi-4 14B", Purpose.Chat, 9.1, "Microsoft: сильна в логіці, математиці й поясненнях.", false, false, ""),
        M("granite3.3:8b", "Granite 3.3 8B", Purpose.Chat, 4.9, "IBM: акуратна й діловита, добре працює з документами.", false, false, "інструменти"),
        M("hermes3:8b", "Hermes 3 8B", Purpose.Chat, 4.7, "Nous Research на основі Llama 3.1: охоче грає ролі, мало відмов.", false, false, "інструменти"),
        M("cogito:8b", "Cogito 8B", Purpose.Chat, 4.9, "Може відповідати одразу або «подумати» глибше. Вміє з інструментами.", false, false, "думає,інструменти"),
        M("gemma3:27b", "Gemma 3 27B", Purpose.Chat, 17.0, "Велика Gemma: дуже розумна, розуміє картинки. Для потужних ПК.", false, false, "зір"),
        M("wizard-vicuna-uncensored:7b", "Wizard Vicuna 7B Uncensored", Purpose.Chat, 3.8, "Стара добра модель без цензури. Легка, відповідає прямо.", true, false, ""),
        M("wizard-vicuna-uncensored:13b", "Wizard Vicuna 13B Uncensored", Purpose.Chat, 7.4, "Більша версія без цензури: розумніша, але повільніша.", true, false, ""),
        // Зображення (моделі, що розуміють картинки)
        M("qwen2.5vl:7b", "Qwen 2.5 VL 7B", Purpose.Chat, 6.0, "Читає фото, скріни, документи й таблиці на картинках.", false, false, "зір"),
        M("qwen2.5vl:3b", "Qwen 2.5 VL 3B", Purpose.Small, 3.2, "Легка модель для картинок: розпізнає текст і описує фото.", false, false, "зір"),
        M("qwen3-vl:8b", "Qwen 3 VL 8B", Purpose.Chat, 6.2, "Нове покоління Qwen для картинок: точніше бачить деталі й текст.", false, false, "зір"),
        M("qwen3-vl:4b", "Qwen 3 VL 4B", Purpose.Small, 3.3, "Компактна Qwen 3 для картинок — швидка навіть на слабкому ПК.", false, false, "зір"),
        M("llama3.2-vision:11b", "Llama 3.2 Vision 11B", Purpose.Chat, 7.8, "Meta: описує зображення, відповідає на питання про фото.", false, false, "зір"),
        M("minicpm-v:8b", "MiniCPM-V 8B", Purpose.Chat, 5.5, "Сильна в розпізнаванні тексту на фото (OCR) і дрібних деталях.", false, false, "зір"),
        M("llava:7b", "LLaVA 7B", Purpose.Chat, 4.7, "Перша популярна модель «бачить картинки». Проста й легка.", false, false, "зір"),
        M("llava:13b", "LLaVA 13B", Purpose.Chat, 8.0, "Більша LLaVA — точніше описує зображення.", false, false, "зір"),
        M("moondream:1.8b", "Moondream 2", Purpose.Small, 1.7, "Крихітна модель для картинок: коротко описує, що на фото.", false, false, "зір"),
        M("huihui_ai/qwen2.5-vl-abliterated:7b", "Qwen 2.5 VL 7B Abliterated", Purpose.Chat, 6.0, "Qwen 2.5 VL без відмов: описує будь-які зображення.", true, false, "зір"),
        M("huihui_ai/qwen3-vl-abliterated:8b", "Qwen 3 VL 8B Abliterated", Purpose.Chat, 6.1, "Qwen 3 VL без відмов — найновіша модель для картинок без цензури.", true, false, "зір"),
        M("huihui_ai/qwen3-vl-abliterated:4b", "Qwen 3 VL 4B Abliterated", Purpose.Small, 3.3, "Легка модель для картинок без цензури.", true, false, "зір"),
        // Код
        M("qwen2.5-coder:3b", "Qwen 2.5 Coder 3B", Purpose.Code, 1.9, "Маленький кодер для автодоповнення й простих завдань.", false, false, "інструменти"),
        M("qwen2.5-coder:1.5b", "Qwen 2.5 Coder 1.5B", Purpose.Code, 1.0, "Найлегший кодер — для дуже слабких ПК.", false, false, ""),
        M("deepcoder:14b", "DeepCoder 14B", Purpose.Code, 9.0, "Кодер, що міркує: добре розв'язує алгоритмічні задачі.", false, false, "думає"),
        // Міркування
        M("deepseek-r1:7b", "DeepSeek R1 7B", Purpose.Reasoning, 4.7, "Міркує крок за кроком (на основі Qwen). Добре з математикою.", false, false, "думає"),
        M("deepseek-r1:1.5b", "DeepSeek R1 1.5B", Purpose.Small, 1.1, "Крихітна модель, що міркує. Для простих задач на слабкому ПК.", false, false, "думає"),
        M("phi4-mini-reasoning:3.8b", "Phi-4 Mini Reasoning", Purpose.Reasoning, 3.2, "Маленька Phi-4, натренована на математиці й логіці.", false, false, "думає"),
        M("cogito:14b", "Cogito 14B", Purpose.Reasoning, 9.0, "Більша Cogito з режимом глибокого міркування.", false, false, "думає,інструменти"),
        // ── без цензури: більше для кожного розділу (huihui_ai, перевірено на ollama.com) ──
        // Чат
        M("huihui_ai/phi4-abliterated:14b", "Phi-4 14B Abliterated", Purpose.Chat, 9.1, "Phi-4 від Microsoft без відмов: сильна логіка й пояснення.", true, false, ""),
        M("huihui_ai/mistral-small-abliterated:24b", "Mistral Small 24B Abliterated", Purpose.Chat, 14.0, "Велика Mistral без відмов. Для потужних ПК.", true, false, "інструменти"),
        M("huihui_ai/granite3.2-abliterated:8b", "Granite 3.2 8B Abliterated", Purpose.Chat, 4.9, "IBM Granite без відмов: діловита, з довгим контекстом.", true, false, "інструменти"),
        M("huihui_ai/exaone3.5-abliterated:7.8b", "EXAONE 3.5 7.8B Abliterated", Purpose.Chat, 4.8, "LG EXAONE без відмов: швидка й розумна для свого розміру.", true, false, ""),
        M("huihui_ai/deephermes3-abliterated:8b", "DeepHermes 3 8B Abliterated", Purpose.Chat, 4.9, "Hermes з режимом міркування, без відмов.", true, false, "думає"),
        // Код
        M("huihui_ai/devstral-abliterated:24b", "Devstral 24B Abliterated", Purpose.Code, 14.0, "Агентний кодер від Mistral без відмов. Для потужних ПК.", true, false, "інструменти"),
        M("huihui_ai/qwen2.5-coder-abliterate:3b", "Qwen 2.5 Coder 3B Abliterated", Purpose.Code, 1.9, "Маленький кодер без відмов — для слабких ПК.", true, false, ""),
        M("huihui_ai/qwen2.5-coder-abliterate:1.5b", "Qwen 2.5 Coder 1.5B Abliterated", Purpose.Code, 1.1, "Найлегший кодер без відмов.", true, false, ""),
        // Зображення
        M("huihui_ai/qwen3-vl-abliterated:2b", "Qwen 3 VL 2B Abliterated", Purpose.Small, 1.9, "Крихітна модель для картинок без цензури.", true, false, "зір"),
        M("huihui_ai/qwen2.5-vl-abliterated:3b", "Qwen 2.5 VL 3B Abliterated", Purpose.Small, 3.2, "Легка Qwen 2.5 VL без відмов: описує фото й читає текст.", true, false, "зір"),
        M("huihui_ai/granite3.2-vision-abliterated:2b", "Granite Vision 2B Abliterated", Purpose.Small, 2.4, "IBM Granite Vision без відмов: документи, таблиці, графіки.", true, false, "зір"),
        // Міркування
        M("huihui_ai/deepseek-r1-abliterated:7b", "DeepSeek R1 7B Abliterated", Purpose.Reasoning, 4.7, "DeepSeek R1 (Qwen) без відмов: міркує крок за кроком.", true, false, "думає"),
        M("huihui_ai/magistral-abliterated:24b", "Magistral 24B Abliterated", Purpose.Reasoning, 14.0, "Міркувальна Mistral без відмов. Для потужних ПК.", true, false, "думає"),
        M("huihui_ai/exaone-deep-abliterated:7.8b", "EXAONE Deep 7.8B Abliterated", Purpose.Reasoning, 4.8, "LG EXAONE Deep без відмов: математика й логіка.", true, false, "думає"),
        M("huihui_ai/openthinker-abliterated:7b", "OpenThinker 7B Abliterated", Purpose.Reasoning, 4.7, "Відкрита модель-мислитель без відмов.", true, false, "думає"),
        M("huihui_ai/phi4-reasoning-abliterated:3.8b", "Phi-4 Mini Reasoning Abliterated", Purpose.Reasoning, 2.5, "Маленька Phi-4, що міркує, без відмов.", true, false, "думає"),
        // Переклад
        M("huihui_ai/hunyuan-mt-abliterated:7b", "Hunyuan MT 7B Abliterated", Purpose.Translation, 4.6, "Перекладач від Tencent без відмов: перекладає будь-який текст.", true, false, ""),
        M("huihui_ai/hy-mt1.5-abliterated:1.8b", "Hunyuan MT 1.5 1.8B Abliterated", Purpose.Translation, 1.1, "Крихітний перекладач без відмов — для слабких ПК.", true, false, ""),
        // Швидкі
        M("huihui_ai/qwen3-abliterated:0.6b", "Qwen 3 0.6B Abliterated", Purpose.Small, 0.4, "Найменша модель без цензури — летить на будь-якому ПК.", true, false, "думає"),
        M("huihui_ai/llama3.2-abliterate:1b", "Llama 3.2 1B Abliterated", Purpose.Small, 1.0, "Крихітна Llama без відмов.", true, false, ""),
        M("huihui_ai/phi4-mini-abliterated:3.8b", "Phi-4 Mini 3.8B Abliterated", Purpose.Small, 2.5, "Phi-4 Mini без відмов: розумна для свого розміру.", true, false, ""),
        M("huihui_ai/deepseek-r1-abliterated:1.5b", "DeepSeek R1 1.5B Abliterated", Purpose.Small, 1.1, "Крихітна модель, що міркує, без відмов.", true, false, "думає"),
        M("huihui_ai/granite3.2-abliterated:2b", "Granite 3.2 2B Abliterated", Purpose.Small, 1.5, "Маленька Granite без відмов.", true, false, ""),
        M("huihui_ai/exaone3.5-abliterated:2.4b", "EXAONE 3.5 2.4B Abliterated", Purpose.Small, 1.6, "Маленька EXAONE без відмов.", true, false, ""),
        // ── додано у 2.8: Qwen 3.8, нові й найпопулярніші моделі (перевірено на ollama.com, 19 листопада 2026) ──
        // Qwen 3.8
        M("qwen3.8:27b", "Qwen 3.8 27B", Purpose.Chat, 18.0, "Найновіша Qwen: код, агенти, дослідження, картинки й відео. Думає перед відповіддю.", false, false, "думає,зір,інструменти,код"),
        M("huihui_ai/Qwen3.8-abliterated:27b", "Qwen 3.8 27B Abliterated", Purpose.Chat, 18.0, "Найновіша Qwen без відмов: код, агенти, картинки. Одна з найсильніших моделей без цензури.", true, false, "думає,зір,інструменти,код"),
        M("huihui_ai/Qwen3.8-abliterated:27b-q3_K", "Qwen 3.8 27B Abliterated (легша)", Purpose.Chat, 14.0, "Та сама Qwen 3.8 без відмов, сильніше стиснута: менше пам'яті, трохи гірша якість.", true, false, "думає,зір,інструменти,код"),
        M("eriktonon/qwen3.8-uncensored:9b", "Qwen 3.8 9B Uncensored", Purpose.Chat, 6.4, "Мала Qwen 3.8 без цензури (дистиляція від спільноти). Бачить картинки, швидка на 8 ГБ.", true, false, "зір"),
        // Нові
        M("mimo-v2.6:9b", "Xiaomi MiMo V2.6 9B", Purpose.Code, 6.6, "Модель Xiaomi для коду й агентів: думає, бачить картинки, пам'ять на 256K.", false, false, "думає,зір,інструменти"),
        M("bonsai-2:27b", "Bonsai 2 27B", Purpose.Chat, 8.3, "Велика модель у «трійковому» стисненні: якість майже як у повної, а розмір як у 12B. Бачить картинки.", false, false, "думає,зір,інструменти"),
        M("bonsai-2:9b", "Bonsai 2 9B", Purpose.Chat, 3.2, "Легка Bonsai 2: бачить картинки й думає, а важить як 4B.", false, false, "думає,зір,інструменти"),
        M("flint:40b", "Flint 40B", Purpose.Code, 23.0, "MoE-модель від Recursive для агентів, що пишуть код. Активна лише ~2B параметрів.", false, true, "думає,інструменти"),
        M("lfm3:1.7b", "LFM3 1.7B", Purpose.Small, 1.1, "Крихітна модель Liquid AI для локальних агентів. Летить на будь-якому ПК.", false, false, "думає,інструменти"),
        // Найпопулярніші зараз
        M("ornith:9b", "Ornith 9B", Purpose.Code, 5.6, "Популярна модель, що вчиться сама на собі; створена для агентів і коду.", false, false, "думає,інструменти"),
        M("ornith:35b", "Ornith 35B", Purpose.Code, 21.0, "Старша Ornith для агентного програмування. MoE — працює швидше за свій розмір.", false, true, "думає,інструменти"),
        M("ornith-1.5:9b", "Ornith 1.5 9B", Purpose.Code, 6.6, "Нова Ornith: агенти й код, а ще бачить картинки.", false, false, "думає,зір,інструменти"),
        M("ornith-1.5:35b", "Ornith 1.5 35B", Purpose.Code, 23.0, "Старша Ornith 1.5 з картинками для складних агентних задач. MoE.", false, true, "думає,зір,інструменти"),
        M("nemotron-3.5-lightning:30b", "Nemotron 3.5 Lightning 30B", Purpose.Chat, 25.0, "NVIDIA, MoE 30B (активні 3B): для агентів, що працюють постійно. Пам'ять на 1M токенів.", false, true, "думає,інструменти,код"),
        // Потужні без цензури
        M("huihui_ai/gemma-4-abliterated:31b", "Gemma 4 31B Abliterated", Purpose.Chat, 20.0, "Найбільша щільна Gemma 4 без відмов: міркування, код, картинки.", true, false, "думає,зір,інструменти,код"),
        M("huihui_ai/gemma-4-abliterated:26b", "Gemma 4 26B Abliterated", Purpose.Chat, 18.0, "Gemma 4 MoE без відмов: активні ~4B, тож жвава для свого розміру. Бачить картинки.", true, true, "думає,зір,інструменти"),
        M("huihui_ai/Qwen3.6-abliterated:27b", "Qwen 3.6 27B Abliterated", Purpose.Chat, 17.0, "Щільна Qwen 3.6 без відмов: код, агенти, картинки.", true, false, "думає,зір,інструменти,код"),
        M("huihui_ai/glm-4.7-flash-abliterated:latest", "GLM 4.7 Flash Abliterated", Purpose.Code, 19.0, "GLM 4.7 Flash без відмов — за словами автора, найсильніша у класі 30B. Код, агенти, міркування.", true, true, "думає,інструменти"),
    ];

    /// <summary>Знайти модель за назвою Ollama («qwen3:8b», «qwen3:8b:latest» теж підходить).</summary>
    public static CatalogModel? Find(string id)
    {
        id = NoLatest(id);
        return All.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    public static string NoLatest(string id) =>
        id.EndsWith(":latest", StringComparison.OrdinalIgnoreCase) ? id[..^7] : id;

    /// <summary>Модель, якої немає в каталозі (встановлена вручну) — щоб показати її в «Встановлених».</summary>
    public static CatalogModel Unknown(string id, double sizeGb) => new()
    {
        Id = id,
        Name = NoLatest(id),
        Purpose = Purpose.Chat,
        SizeGb = Math.Round(sizeGb, 1),
        Description = "Модель, встановлена окремо. Опису в каталозі немає.",
        Uncensored = id.Contains("abliterat", StringComparison.OrdinalIgnoreCase) || id.Contains("uncensored", StringComparison.OrdinalIgnoreCase)
                     || id.Contains("dolphin", StringComparison.OrdinalIgnoreCase),
        Moe = false,
        Tags = [],
        Known = false,
    };
}
