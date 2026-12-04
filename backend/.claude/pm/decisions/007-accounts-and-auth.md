# 007 · Акаунти: вхід через Google, історія на сервері, аналітика відвідувань

- **Статус:** accepted (власник, 2026-11-30). Аналітика — Cloudflare Web Analytics, свій лічильник — в «Ідеях». Домен — `prepround.net` (власник купить пізніше); контакт — `prepround.app@gmail.com`; localStorage-історію зі старої адреси при зміні домену не переносимо.
- **Хто запропонував:** власник (запит 2026-11-30: вхід Google, історія на сервері з перенесенням із пристрою, видно, чи заходять люди й чи проходять тести, згодом питання від користувачів з модерацією). Варіанти й деталі зібрав PM, факти перевірено наживо 2026-11-30 (джерела в кінці).
- **Змінює після схвалення:**
  - ADR 001, «Дані користувача»: «Реєстрації немає. Сервер не зберігає нічого про користувача» → вхід необов'язковий, без входу все як було;
  - ADR 005, розділ 5: на Render замість `prepround_reader` — роль `prepround_app` (каталог лише `SELECT`, таблиці акаунтів — запис);
  - spec 3.5, 5 (вступ «Усі ендпоінти анонімні»), 5.2, 6; `backend/.claude/CLAUDE.md` («Акаунтів і персональних даних немає», ключі сховища фронту) — перелік у розділі 11.

## Контекст

- Історія й «вже бачені» живуть лише в `localStorage` (`prepround.history.v1`, до 200 тестів, `HistoryStore`; `prepround.seen.v1`, `SeenStore`). Людина, яка готується з телефона в дорозі й з ноутбука ввечері, бачить дві різні історії, а слабкі теми рахуються лише за половиною її тестів. Нова машина чи очищений браузер стирають усе.
- Власник не бачить, чи хтось із інтернету взагалі заходить на сайт і доходить до результату.
- **Обмеження стеку:**
  - фронт `prepround.pages.dev` і API `prepround-api.onrender.com` — **різні сайти**: `pages.dev` і `onrender.com` обидва в Public Suffix List (перевірено 2026-11-30). Кукі API для фронту — сторонні, а Safari й Firefox блокують їх за замовчуванням із 2020 року (Chrome лишив, але в Incognito блокує). Тож сесія в кукі ненадійна без власного домену на обох;
  - Render Free (0,1 CPU, засинає після 15 хв, без cron і фонових задач), Neon Free (1 ГБ, 100 CU-год), без бюджету й без банківської картки;
  - **власного домену немає** → немає DNS, тобто немає перевіреного відправника пошти (SPF/DKIM) і немає Search Console «Domain property»;
  - API зараз лише читає БД (роль `prepround_reader`, ADR 005); захист — rate limit 30/хв на IP і ліміт тіла 1 МБ.

## 1. Як входити: порівняння

| Варіант | Що потрібно в нашому стеку | Персональні дані на сервері | Ризики | Вердикт |
|---|---|---|---|---|
| **Google (Google Identity Services, ID token)** | Web client ID у Google Cloud (безкоштовно, без картки), кнопка GIS у фронті, перевірка підпису JWT на API за ключами Google | лише `sub` (стабільний id акаунта Google) | залежність від Google; consent screen вимагає сторінку політики конфіденційності й перевірений домен (Search Console для `prepround.pages.dev`); не в кожного є Google-акаунт | **рекомендую** |
| Логін і пароль | хешування (PBKDF2/Argon2), скидання пароля й підтвердження пошти → потрібна розсилка, а без домену листи з Gmail-відправника падають у спам | email + хеш пароля | найбільша відповідальність: витік хешів, перебір, фішинг, «забув пароль» без пошти неможливий | відкинуто |
| Magic link (лист із посиланням) | сервіс розсилки (Resend, Brevo) з перевіреним доменом-відправником | email | без власного домену не працює надійно; ліміти безкоштовних планів | відкинуто до домену |
| Passkeys (WebAuthn) | бібліотека `Fido2.AspNet` 4.3.3, RP ID = домен фронту (`prepround.pages.dev`) | публічний ключ, id облікових даних | ключі прив'язані до RP ID: перехід на `prepround.app` вимагатиме Related Origin Requests або повторної реєстрації; відновлення без пошти — лише синхронізовані ключі; більше коду (реєстрація + вхід + кілька ключів) | кандидат №2 пізніше |
| GitHub OAuth | OAuth App, code flow із client secret на API | `id` GitHub | аудиторія — розробники, тож доречно; але секрет на сервері й redirect-потік | кандидат №2 пізніше |

**Рекомендація: лише Google зараз,** а схема БД одразу має таблицю `user_identities (provider, subject)`, щоб GitHub чи passkeys додались без міграції даних. Чому Google:

- найменше персональних даних: сервер зберігає тільки `sub`, ніяких паролів і email;
- нічого не треба надсилати поштою, тож власний домен не потрібен;
- потік без секрету на сервері: GIS у браузері віддає підписаний ID token, API лише перевіряє його підпис і поля (документація Google, «Verify the Google ID token»). Client ID — не секрет, лежить у git;
- GIS на Chrome працює через FedCM (обов'язково для бібліотеки з серпня 2025), тобто не залежить від сторонніх кукі.

## 2. Модель автентифікації

1. Фронт **ліниво** вантажить `https://accounts.google.com/gsi/client` лише тоді, коли людина відкриває вхід (кнопка «Увійти» на `/settings` або в шапці). Хто не входить, той Google-скрипт не завантажує, і Google про візит не дізнається.
2. Кнопка «Sign in with Google» (режим popup / JS callback, FedCM) → `credential` (ID token, JWT) → `POST /api/auth/google { "credential": "…" }`.
3. API перевіряє ID token: підпис за JWKS Google (OIDC discovery `https://accounts.google.com/.well-known/openid-configuration`; ключі кешує `ConfigurationManager<OpenIdConnectConfiguration>` з налаштуваннями за замовчуванням: автооновлення раз на 12 год і негайний `RequestRefresh` для невідомого `kid`, частоту якого обмежує сама бібліотека. `Cache-Control` бібліотека не читає; ротацію ключів Google це покриває, уточнено 2026-11-30 після PRP-051), `iss` ∈ {`accounts.google.com`, `https://accounts.google.com`}, `aud` = `Auth:Google:ClientId`, `exp` не минув (допуск 2 хв), `sub` непорожній. **Ідентифікатор — `sub`, не email** (email може змінюватись; так радить Google).
4. API знаходить або створює користувача й видає **власний сесійний токен**: 32 випадкові байти (`RandomNumberGenerator`), base64url. У БД лежить лише SHA-256 від токена. Відповідь: `{ "token": "…", "expiresAt": "…", "user": { "createdAt": "…" } }`.
5. Фронт тримає токен у `localStorage` під ключем `prepround.auth.v1` (через `core/storage.ts`) разом з ім'ям, email і адресою фото (власник 2026-12-02; лише `lh3.googleusercontent.com`, у CSP `img-src`) для показу, які він сам розкодував із `credential`. **На сервер ім'я та email не потрапляють.** `ApiService` додає `Authorization: Bearer <token>` до запитів `/api/me/*` і `POST /api/tests`.
6. Термін: сесія живе 60 днів від останнього використання (`last_used_at` оновлюється не частіше разу на добу), не більше 10 сесій на користувача (найстаріша видаляється). Вихід — `DELETE /api/auth/session` видаляє рядок. `401` від API → фронт стирає `prepround.auth.v1` і показує «Сесія закінчилась, увійдіть знову».

**Чому не кукі:** різні сайти (Контекст). **Чому не JWT від API:** непрозорий токен у БД відкликається одним `DELETE` (вихід, видалення акаунта), не потребує ключа підпису в змінних Render і ротації. Перевірка — один індексований `SELECT` на запит до `/api/me/*`, а ці запити й так ідуть у БД. **Чому не передавати ID token Google на кожен запит:** він живе ~1 год, а тихе поновлення через One Tap ненадійне.

**XSS:** токен у `localStorage` вкраде будь-який скрипт на сторінці. Ризик прийнятний, бо в нас немає стороннього JS, крім GIS, а контент іде лише через pipe з екрануванням. Додатковий захист — CSP через `public/_headers` Cloudflare Pages (розділ 8), у картці фронту входу PRP-053.

**Реалізація на API:** власний `AuthenticationHandler` схеми `Session` (`Prepround.Api`), який хешує Bearer і шукає сесію через абстракцію з Application; `[Authorize]` на контролерах `/api/me`. Перевірку ID token ховає `IGoogleIdTokenVerifier` (Application), реалізація в Infrastructure на `Microsoft.IdentityModel.Protocols.OpenIdConnect` 8.23.0 (є збірка `net10.0`; та сама бібліотека, яку тягне `JwtBearer` 10.0.15; без Newtonsoft.Json). `Google.Apis.Auth` 1.78.0 відкинуто: тягне `Google.Apis.Core` з Newtonsoft.Json і `System.Management`.

## 3. Схема БД (одна міграція `Accounts`)

| Таблиця | Колонки | Примітки |
|---|---|---|
| `Users` | `Id uuid PK`, `Role text NOT NULL DEFAULT 'user'` (check: `user`, `moderator`, `admin`), `CreatedAt timestamptz`, `LastSeenAt timestamptz` | ролі лише закладено; `admin` власнику ставить SQL |
| `UserIdentities` | `Provider text`, `Subject text` — PK (`Provider`, `Subject`); `UserId uuid FK → Users ON DELETE CASCADE`, `CreatedAt` | `Provider = 'google'`; потім `github`, `passkey` |
| `UserSessions` | `Id uuid PK`, `UserId FK CASCADE`, `TokenHash bytea UNIQUE`, `CreatedAt`, `LastUsedAt`, `ExpiresAt` | прострочені видаляються під час входу цього користувача (cron на Render Free немає) |
| `TestResults` | `Id bigint identity PK`, `UserId FK CASCADE`, `ClientId bigint` (UNIQUE з `UserId`), `FinishedAt timestamptz`, `FieldId text`, `Setup jsonb`, `Correct int`, `Total int`, `Percent int`, `ElapsedMs bigint`, `Topics jsonb`, `Answers jsonb`, `CreatedAt` | `ClientId` = `HistoryEntry.id` (мс) — і id сторінки `/history/:id`, і ключ ідемпотентного перенесення; до 200 результатів на користувача (як `HISTORY_LIMIT`), найстаріші видаляються |
| `UserSeenQuestions` | `UserId FK CASCADE`, `QuestionId text` — PK обидва | без FK на питання: id стабільні, деактивовані лишаються; до 10 000 на користувача |

- FK на `Questions` немає ніде: питання деактивуються, а історія лишається.
- Обсяг: результат на 20 питань ≈ 2 КБ → 1 ГБ Neon вистачить приблизно на 500 тис. збережених тестів.
- **Під модерацію (лише закласти, не робити):** колонка `Role`. Майбутня таблиця `QuestionSuggestions` (`UserId`, `TopicId`, `Payload jsonb`, `Status` pending/approved/rejected, `ReviewedBy`, `ReviewedAt`) — окремим ADR. Схвалена пропозиція **не пишеться в `Questions` напряму**: вона стає YAML у `content/` і проходить фактчек і `import` (ADR 002, 004). Так git лишається джерелом правди, а в кожного питання є `sources`. Публічне ім'я автора пропозиції — нові персональні дані, тож теж у тому ADR. **Реалізовано в ADR 009 (2026-12-04):** адмін — з конфігурації, а не з `Role`; email зберігається лише в пропозиції до останнього листа.

## 4. Роль Neon із записом

- Нова роль `prepround_app` замість `prepround_reader` у змінній Render `ConnectionStrings__Prepround`:
  - каталог (`Fields`, `Levels`, `Directions`, `Stacks`, `StackTopics`, `Topics`, `Questions`, `QuestionTranslations`, `__EFMigrationsHistory`) — лише `SELECT`: навіть зламаний API не змінить контенту;
  - `Users`, `UserIdentities`, `UserSessions`, `TestResults`, `UserSeenQuestions` — `SELECT, INSERT, UPDATE, DELETE`; на identity-послідовність `TestResults` — `USAGE`.
- Гранти лежать в ідемпотентному скрипті `backend/deploy/neon-app-role.sql` (без пароля; `CREATE ROLE` власник робить окремо, як у ADR 005). Права **на кожну таблицю явно**, без `ALTER DEFAULT PRIVILEGES … INSERT`: майбутня таблиця не отримає запису «сама». Картка, яка додає таблицю, доповнює скрипт, а тест на Testcontainers проганяє скрипт і перевіряє `has_table_privilege` для кожної таблиці моделі EF (правило 14: структурно, а не «не забудь»).
- `prepround_reader` лишається до кінця етапу як відкат: повернути старий рядок у Render = API знову лише читає, а вхід ламається з `5xx`, каталог і тести працюють.
- Міграції й імпорт — як і раніше від `preprounddb_owner` з терміналу власника, `Database.Migrate()` на старті не вмикаємо (ADR 005).

## 5. Перенесення історії з пристрою

1. Після першого входу на цьому пристрої, якщо `prepround.history.v1` або `prepround.seen.v1` непорожні, фронт питає: «На цьому пристрої N тестів. Перенести їх в акаунт?» — «Перенести» / «Не зараз». **Без мовчазного перенесення:** на спільному комп'ютері чужа історія не має потрапити в акаунт.
2. «Перенести»: `POST /api/me/seen` (усі id, ≤ 10 000), потім `POST /api/me/results` пачками до 50 записів. Сервер ідемпотентний за (`UserId`, `ClientId`): повтор після обриву (холодний старт Render ~25 с) дублікатів не дає. Після успіху всіх пачок фронт видаляє локальні `history.v1` і `seen.v1`.
3. «Не зараз»: локальні дані лишаються, а в `prepround.auth.v1` ставиться позначка «питали», щоб не питати щоразу; кнопка «Перенести з цього пристрою» лишається на `/settings`.
4. Поки людина в акаунті, джерело історії й «вже бачених» — сервер. Завершений тест спершу кладеться в `prepround.outbox.v1`, потім іде `POST /api/me/results`; невдача → повтор при наступному відкритті сайту чи вході. Після виходу видно лише локальні дані цього пристрою (якщо їх не переносили).
5. **«Вже бачені» для входу:** `POST /api/tests` з дійсним Bearer сам додає `UserSeenQuestions` вибраних тем до `excludeQuestionIds`; клієнт в акаунті шле лише id питань із результатів, що ще чекають у `prepround.outbox.v1` (зазвичай `[]`; уточнено 2026-11-30, PRP-054). Недійсний або прострочений токен у `POST /api/tests` ігнорується (тест не має падати через вхід), а `/api/me/*` з ним дають `401`. Збереження результату додає його питання в `UserSeenQuestions`.
6. «Очистити історію» в акаунті — `DELETE /api/me/results` (результати й «вже бачені», як spec 3.5).

## 6. Що стає з «відповіді перевіряє клієнт»

- **Лишається:** API й далі віддає тест з `isCorrect` і поясненнями, «Перевірити» і результат рахуються в браузері миттєво, як у spec 3.3. Рейтингів і порівняння між людьми немає, тож підробка обманює лише себе.
- **Нове:** `POST /api/me/results` приймає налаштування, `finishedAt`, `elapsedMs` і відповіді (`questionId`, `selectedKeys`), а **`correct`, `total`, `percent` і `topics` сервер перераховує сам** з опцій у БД за правилами spec 3.3 (рівна множина, часткових балів немає). Розбіжності з клієнтом не зберігаються, а історія в акаунті не залежить від версії фронту. Валідація: `fieldId` існує, питання існують (активні чи ні), `selectedKeys` у межах кількості варіантів, без дублікатів id, 1–100 питань, `finishedAt` не в майбутньому (+5 хв), `elapsedMs` 0…24 год.
- Логіка оцінювання житиме у двох місцях (`grading.ts` і C#). Захист — однакові випадки в тестах обох репо (картка PRP-052 перелічує їх).
- Розбір питань в історії (ідея з knowledge) стане можливим пізніше: відповіді на сервері вже будуть.

## 7. Видалення акаунта, експорт, конфіденційність (GDPR)

- **Видалення:** `DELETE /api/me` → `CASCADE` прибирає все (сесії, ідентичності, результати, бачені) в одній транзакції, відповідь `204`. Фронт стирає `prepround.auth.v1` і викликає `google.accounts.id.revoke(sub)`. Без «кошика» й без відкладеного видалення.
- **Експорт:** `GET /api/me/export` → JSON з `createdAt`, `provider`, усіма результатами й баченими id; фронт зберігає файлом (GDPR ст. 15, 20).
- **Сторінка `/privacy`** (uk, en), посилання з футера, `/settings` і кнопки входу; її ж адреса йде в Google consent screen. Зміст:
  - хто відповідає й контакт (питання до власника);
  - що зберігаємо: id акаунта Google (`sub`), дату створення й останнього входу, результати тестів і бачені питання; email, ім'я й фото на сервер не потрапляють (виняток з 2026-12-04 — email у пропозиції питання до останнього листа, ADR 009);
  - навіщо й підстава: синхронізація історії, яку людина сама увімкнула входом (ст. 6(1)(b), виконання послуги);
  - де: Neon і Render у Франкфурті (ЄС), Cloudflare (фронт і аналітика), Google (вхід); IP використовується лише в пам'яті API для rate limit, хостинги ведуть свої журнали запитів;
  - скільки: доки існує акаунт; сесії — 60 днів без використання;
  - права: експорт і видалення з `/settings` без листів; відкликання доступу Google — `myaccount.google.com/permissions`;
  - без входу: усе лишається на пристрої, як зараз;
  - аналітика: Cloudflare Web Analytics без кукі й без `localStorage`;
  - вік: сервіс не для дітей до 16 років.
- **Кукі-банер не потрібен:** власних кукі немає, `localStorage` з токеном — суто необхідне для послуги, яку людина запросила (ePrivacy 5(3)); аналітика без клієнтського стану.
- Правки тексту політики юридично не перевірені; це шаблон для пет-проєкту, власник вирішує, чи показати його юристу.

## 8. CORS, CSP і rate limiting

- **CORS:** без змін політики (`WithOrigins(Cors:Origins)`, `AllowAnyMethod`, `AllowAnyHeader`), **без `AllowCredentials`** (кукі не використовуємо). Новий заголовок `Authorization` робить запити непростими, тож додаємо `SetPreflightMaxAge(10 хв)`, щоб не платити preflight за кожен запит. Охоронний `Api/CorsTests` доповнюється preflight з `Authorization` і `DELETE`.
- **Rate limiting** (вбудований `RateLimitPolicies`):
  - `auth` — `POST /api/auth/google`: 10/хв на IP;
  - `account` — усі `/api/me/*` і `DELETE /api/auth/session`: 60/хв на id користувача (після автентифікації; для анонімного — IP);
  - `tests` — без змін, 30/хв на IP;
  - тіло: 1 МБ (наявний ліміт), пачка `results` ≤ 50, `seen` ≤ 10 000 id.
- **CSP** (`PreproundWeb/public/_headers`): `script-src 'self' https://accounts.google.com/gsi/client https://static.cloudflareinsights.com`, `connect-src 'self' https://prepround-api.onrender.com https://accounts.google.com/gsi/ https://cloudflareinsights.com`, `frame-src https://accounts.google.com/gsi/`, `style-src 'self' 'unsafe-inline' https://accounts.google.com/gsi/style` (список з документації GIS, звірити в картці). `theme-init.js` уже окремим файлом (knowledge, «Оформлення»), тож `'unsafe-inline'` для скриптів не треба. **Але** збірка Angular з `inlineCritical` (beasties) кладе в `index.html` inline-`<script>`, який перемикає `media` основного CSS з `print` на `all` (перевірено на `dist/web/browser/index.html` 2026-11-30). Під `script-src 'self'` його заблоковано, і сайт лишиться без основних стилів. Тому PRP-053 вимикає `inlineCritical` в `angular.json`, а не додає хеш. Список доменів GIS звірено з developers.google.com/identity/gsi/web/guides/get-google-api-clientid 2026-11-30; COOP не задаємо (з FedCM не потрібен).

## 9. Аналітика відвідувань і завершених тестів (без прив'язки до входу)

| | Cloudflare Web Analytics | Власний лічильник |
|---|---|---|
| Що бачимо | перегляди сторінок, «візити» (перегляд, що прийшов з іншого сайту), джерела, країни, пристрої; SPA-маршрути через History API → перегляди `/result` = **завершені тести** (сторінка під guard `hasResult`) | що закладемо: «тест створено» (`POST /api/tests`), «тест завершено» |
| Робота | власник: Pages → проєкт → Metrics → Web Analytics → Enable; сніпет додається з наступним деплоєм. Коду 0 | таблиця `DailyStats (Day, Metric, Count)`, ендпоінт, ping з фронту, rate limit, ще одна таблиця для ролі |
| Приватність | без кукі й `localStorage`, без унікальних відвідувачів за IP | агрегати без id, без IP |
| Мінуси | блокується адблоками (серед розробників — суттєва частка); власних подій немає; повні дані 7 днів, далі ~10 % вибірка, історія 6 міс. | пишемо й підтримуємо самі; боти можуть накрутити |

**Рекомендація: Cloudflare Web Analytics зараз** (картка власника PRP-056, можна одразу після схвалення ADR). Власний лічильник — в «Ідеї»: повертаємось, якщо за 2–4 тижні перегляди `/result` виглядатимуть неправдоподібно (адблоки). Найдешевший варіант тоді — лічити `POST /api/tests` на сервері без змін фронту.

## 10. Порядок і безпечний запуск

1. Власник схвалює ADR і відповідає на питання (розділ 12).
2. PRP-056 (власник, аналітика) — будь-коли після схвалення.
3. PRP-049 (`/privacy`) і PRP-048 (власник: OAuth-клієнт у статусі Testing, Search Console). Google вимагає адресу політики ще до публікації застосунку.
4. PRP-050 → PRP-051 → PRP-052 (бекенд).
5. PRP-053 → PRP-054 → PRP-057 (фронт). **Кнопка входу ховається, доки `googleClientId` в `environment*.ts` порожній (`''`)** (правило 32: увімкнення — окремий перемикач, а не порядок push).
6. PRP-055 (власник, прод): міграція й роль у Neon → змінна Render → push бекенду → `curl` → `googleClientId` у прод-environment → push фронту → вхід із двох пристроїв.

## 11. Що змінити в spec і CLAUDE.md після схвалення (PM пропонує, головна сесія вносить)

> **2026-11-30:** PM підготував усі правки нижче разом із контрактом PRP-051/052 (spec 3.5, 3.8, 5, 5.2–5.6, 6; CLAUDE.md) патчем `backend/.claude/reports/stage6-spec-claude.patch`; головна сесія застосовує `git apply`. Рішення про дати: API віддає ISO 8601 з `+00:00`, а фронт нормалізує `finishedAt` у `api.service.ts` до `toISOString()` (`Z`), PRP-054.

- **spec 3.5:** заголовок «(лише на пристрої)» → «на пристрої або в акаунті»; абзац про вхід, джерело даних, перенесення, outbox; «Очистити історію» в акаунті стирає серверні дані.
- **spec, новий 3.8 «Акаунт (необов'язковий)»:** вхід Google, що зберігається, вихід, видалення, експорт, `/privacy`, 401 → вихід.
- **spec 5, вступ:** «Усі ендпоінти анонімні» → «Анонімні всі, крім `/api/me/*` і `DELETE /api/auth/session` (Bearer)»; новий код помилок `Auth.*`, `401` без тіла.
- **spec 5.2:** необов'язковий Bearer додає «вже бачені» акаунта; недійсний токен ігнорується.
- **spec, нові 5.4 `POST /api/auth/google`, `DELETE /api/auth/session`; 5.5 `GET/DELETE /api/me`, `GET /api/me/export`; 5.6 `GET/POST/DELETE /api/me/results`, `GET /api/me/results/{clientId}`, `POST /api/me/seen`** (форми DTO дають картки PRP-051 і PRP-052).
- **spec 6:** прибрати «акаунти й синхронізація історії між пристроями»; «питання від користувачів» лишається, з приміткою «ролі закладено, ADR 007».
- **CLAUDE.md, «Продукт коротко»:** «Реєстрації немає: історія й «вже бачені» — на пристрої» → «Вхід необов'язковий (Google, ADR 007): без нього історія на пристрої, з ним — у акаунті».
- **CLAUDE.md, «Конвенції»:** «Акаунтів і персональних даних немає» → «Персональних даних мінімум: на сервері лише Google `sub` і результати тестів; email, ім'я й IP не зберігаємо. Нова таблиця = гранти в `backend/deploy/neon-app-role.sql`».
- **CLAUDE.md, «Секрети»:** на Render — рядок `prepround_app`; `Auth:Google:ClientId` не секрет, лежить у `appsettings.Production.json`.
- **CLAUDE.md, «Фронтенд»:** ключі `prepround.auth.v1`, `prepround.outbox.v1`; Bearer додає лише `ApiService`; GIS вантажиться ліниво.
- **CLAUDE.md, список ADR:** + «007 акаунти».

## 12. Питання до власника

1. **Контакт у політиці й consent screen.** Google показує людям «User support email» на екрані входу. Яку адресу публікуємо (особистий Gmail чи окрема скринька)?
2. **Search Console.** Для перевірки `prepround.pages.dev` Google дасть HTML-файл або мета-тег; його треба буде закомітити в `PreproundWeb/public/` чи `index.html` (головна сесія може це зробити за твоїм файлом). Якщо Google не прийме URL-prefix на `pages.dev` (ризик, не перевірено), застосунок лишиться в статусі Testing: до 100 тестових користувачів за списком, що для старту теж годиться.
3. **Аналітика:** Cloudflare Web Analytics зараз, власний лічильник — у «Ідеях». Згоден?

## Відкинуто

| Варіант | Причина |
|---|---|
| Сесія в кукі API | фронт і API — різні сайти (PSL), Safari й Firefox блокують сторонні кукі |
| Анонімний id пристрою з історією на сервері | не дає синхронізації між пристроями без входу; ADR 001 уже відкинув |
| JWT, підписаний API | ключ підпису в змінних Render і ротація; відкликання при виході/видаленні складніше; виграшу без кількох серверів немає |
| ID token Google на кожен запит | живе ~1 год, тихе поновлення ненадійне |
| `Google.Apis.Auth` | тягне Newtonsoft.Json і `System.Management`; та сама перевірка є в `Microsoft.IdentityModel` |
| Зберігати email чи ім'я на сервері | не потрібні для послуги; показ імені — з `credential` на пристрої |
| HMAC від `sub` замість `sub` | ще один секрет, втрата якого губить усі акаунти; `sub` і так непрозорий |
| Пароль, magic link | розділ 1 |
| Мовчазне перенесення локальної історії | спільний пристрій → чужа історія в акаунті |
| Запис схваленої пропозиції прямо в `Questions` | обходить фактчек і git (ADR 002, 004) |
| Власний лічильник зараз | Cloudflare WA відповідає на питання власника без коду |

## Джерела (перевірено 2026-11-30)

- Google: «Verify the Google ID token on your server side» (developers.google.com/identity/gsi/web/guides/verify-google-id-token), «Migrate to FedCM» (developers.google.com/identity/gsi/web/guides/fedcm-migration), brand verification і authorized domains (developers.google.com/identity/protocols/oauth2/production-readiness/brand-verification, support.google.com/cloud/answer/13464321).
- Public Suffix List: `pages.dev` (рядок 12831), `onrender.com` (рядок 15805), publicsuffix.org/list/public_suffix_list.dat.
- Сторонні кукі: privacysandbox.google.com/blog/update-on-plans-for-privacy-sandbox-technologies (Chrome лишає), Safari й Firefox блокують з 2020.
- Cloudflare Web Analytics: developers.cloudflare.com/pages/how-to/web-analytics, …/web-analytics/get-started/web-analytics-spa, …/web-analytics/faq, blog.cloudflare.com/privacy-first-web-analytics.
- NuGet (2026-11-30): `Microsoft.AspNetCore.Authentication.JwtBearer` 10.0.15 → `Microsoft.IdentityModel.Protocols.OpenIdConnect` 8.19.2 (остання 8.23.0, `net10.0`, залежності лише `Microsoft.IdentityModel.*` і `System.IdentityModel.Tokens.Jwt`); `Google.Apis.Auth` 1.78.0 (Apache-2.0) → `Google.Apis.Core` → Newtonsoft.Json 13.0.4; `Fido2.AspNet` 4.3.3.
