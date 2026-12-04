# Amazon Ergo 1.0: пять тестов / five tests

[Играть и скачать результаты (RU)](https://kostikoneuro.github.io/amazon-ergo-1-0-solo/?lang=ru) · [Play the results (EN)](https://kostikoneuro.github.io/amazon-ergo-1-0-solo/?lang=en)

Amazon Ergo 1.0 в Claude Code через OpenRouter (провайдер Amazon Bedrock), максимальный уровень размышлений: пять заданий, по одному промпту, без правок. Оценка 34/50. Все модели канала в одной таблице: https://rating.kostya.app

| # | Тест / Test | Время | Токены | По API OpenRouter | Оценка |
|---|---|---:|---:|---:|---:|
| 01 | [Снежный шар Tumblewick / The Tumblewick snow globe](https://kostikoneuro.github.io/amazon-ergo-1-0-solo/1-snow-globe/?lang=ru) | 20:40 | 9.0 млн | $0.75 | 5,5/10 |
| 02 | [SnowDesk: снег на рабочем столе / SnowDesk: snow on your desktop](https://kostikoneuro.github.io/amazon-ergo-1-0-solo/2-desktop-snow/?lang=ru) | 41:34 | 22.9 млн | $1.63 | 8/10 |
| 03 | [Снеговик, который хотел увидеть лето / The Snowman Who Wanted to See Summer](https://kostikoneuro.github.io/amazon-ergo-1-0-solo/3-cartoon/?lang=ru) | 17:07 | 7.5 млн | $0.76 | 6/10 |
| 04 | [Бот Whiteout против чемпиона / Whiteout vs the champion](https://kostikoneuro.github.io/amazon-ergo-1-0-solo/4-snowball-bot/?lang=ru) | 2:10:48 | 10.4 млн | $0.78 | 10/10 |
| 05 | [Solara Bay: Rewind / Solara Bay: Rewind](https://kostikoneuro.github.io/amazon-ergo-1-0-solo/5-gta/?lang=ru) | 13:30 | 5.8 млн | $0.57 | 4,5/10 |
| | **Итого / Total** | **3:43:39** | **55.5 млн** | **$4.49** | **34/50** |

Из 55.5 млн токенов 54.1 млн взяты из кэша. Музыку для мультфильма модель заказала через kie.ai ($0,06), картинки рисовала кодом. Ergo видит только текст, поэтому свои игры проверяла вслепую: через код страницы, консоль и подсчёт пикселей.

Файлы модели лежат без изменений: `*/game/index.html`, бот `4-snowball-bot/arena/bots/my-bot.js`, исходники SnowDesk в `2-desktop-snow/source`. SnowDesk для Windows 11: распакуйте [snowdesk.zip](2-desktop-snow/snowdesk.zip) и запустите `SnowDesk.exe`. Программа не подписана, Windows может предупредить (SmartScreen); zip проверен Защитником Windows. Three.js (тесты 01 и 05) грузится с CDN.

The model files are unchanged. SnowDesk is a ready Windows 11 app: unzip `snowdesk.zip` and run `SnowDesk.exe` (unsigned, SmartScreen may warn; scanned by Windows Defender). Costs are the real OpenRouter API spend.

[Telegram](https://t.me/kostik_neuro) · [YouTube](https://www.youtube.com/@kosti_neuro) · [Рейтинг / Rating](https://rating.kostya.app)
