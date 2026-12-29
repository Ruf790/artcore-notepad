# ArtCore Notepad

Быстрый редактор текста и кода для Windows. Программа семейства ArtCore, рядом с Client, Player, Music, Convert, Sound и Browser.

*A quick text and code editor for Windows. English below.*

![Тёмная тема](docs/dark.png)

![Раскладка окна](docs/layout.png)

![Ошибка в PHP](docs/errors.png)

![База данных](docs/database.png)

![GitHub](docs/github.png)

Свои значки для 30 типов файлов в Проводнике (галочка в установщике, потом «Настройки» → «Программа по умолчанию для файлов…»):

![Значки файлов](docs/file-icons.png)

![Почему запрос медленный](docs/explain.png)

![Проверка безопасности](docs/security.png)

![Отладка PHP](docs/debug.png)

![Светлая тема с классической панелью](docs/classic.png)

![Сравнение](docs/compare.png)

## Возможности

- **Подсказки в коде PHP**: над функцией написано, сколько раз она используется, щелчок открывает все места. В конце строки видно, что значат числа, `true` и `null` в вызове.
- **Теги HTML парой**: `</div>` появляется сам, переименование одного тега меняет и второй.
- **Точки останова с условием** и точки, которые не останавливают, а пишут значения в «Вывод»: правый щелчок по номеру строки.
- **Правка кода моделью на вашем компьютере** `Ctrl+Shift+I`: видно, что было и что предлагается, принять можно целиком или по частям. Она же напишет описание коммита.
- **GitHub внутри** `Ctrl+Shift+J`: вход через браузер, запросы на слияние с обсуждением и кнопкой «Слить», задачи (Issues), релизы. Новый запрос создаётся из вашей ветки, новый релиз с тегом, описанием и файлами, и видно, когда сборка прикрепила к нему установщик.
- **Клонирование**: список ваших проектов на GitHub с поиском или любой адрес.
- **Папка на GitHub одной кнопкой**: перед отправкой программа ищет в файлах и в истории коммитов пароли, ключи и дампы базы. По умолчанию проект закрытый.
- **JavaScript и CSS как PHP**: `F12` из `onclick="…"` к функции в `.js`, из `class="…"` к правилу CSS, `Shift+F12` где используется, подсказки с функциями проекта, список классов CSS, которых нигде нет.
- **История Git** `Ctrl+Shift+H`: все коммиты с ветками, что изменилось в каждом файле. Отменить последний коммит, вернуть как было до старого, повторить в другой ветке, влить ветку, отложить изменения на потом.
- **Рефакторинг PHP**: выделенный код в функцию `Ctrl+Alt+M` (параметры и результат программа найдёт сама), выражение в переменную `Ctrl+Alt+V`, заготовка PHPDoc `Ctrl+Alt+J`.
- **Проверка под версию PHP** от 7.4 до 8.5: чего там уже нет, что устарело, чего ещё нет.
- **Сравнение двух папок**: каких файлов не хватает и какие отличаются, копирование в обе стороны.
- **Нумерация** строк и столбца `Alt+C`, **история буфера обмена** `Ctrl+Shift+V`, **просмотр байтов (HEX)**, **`.editorconfig`** проекта.
- **Черновик PHP** `Ctrl+Alt+N`: пара строк кода, `Ctrl+Enter`, и результат внизу. Одной строкой подключает сайт. Выделенный код любого файла выполняет `Ctrl+Alt+Enter`.
- **Что нигде не используется**: функции, методы, файлы и строки перевода, на которые в проекте никто не ссылается.
- **Недостающие строки перевода**: `$lang->title`, `$lang['title']` или `__('page.title')` подчёркнуто, если её нет в каком-то языке, `Ctrl+.` добавляет во все сразу.
- **Проверенные находки** скрываются из списка и возвращаются, только если строка изменится.
- **Курсоры на всех совпадениях** `Ctrl+Alt+Shift+D`, строкой выше и ниже `Ctrl+Alt+↑ ↓`, в концах выделенных строк `Alt+Shift+I`.
- **Коммит одного места**: щёлкните полоску изменения и нажмите «Закоммитить это место», остальные правки файла останутся.
- **Свои команды**: программа получает выделенный текст и возвращает результат в текст, в новую вкладку или вниз. Описываются в `commands.json`, примеры внутри, клавиши назначаются.
- **Описание функции при наведении**: параметры, типы и пояснения из PHPDoc, результат, исключения. С клавиатуры `Ctrl+K`, затем `Ctrl+I`.
- **Код функции под строкой** `Alt+F12`: объявление видно прямо в тексте, без перехода.
- **Изменения после коммита**: полоска у номеров строк, щелчок показывает прежний текст и кнопку «Вернуть как было», `Alt+F5` ведёт к следующему изменению.
- **Поиск в заголовке окна** `Ctrl+P`: файлы проекта и недавние, `>` команды, `:` строка, `@` функции и классы, `#` текст во всех файлах, `?` подсказка.
- **Свободная раскладка**: боковая панель слева или справа, нижняя снизу, справа или скрыта, меню в одной строке с заголовком, вкладки в несколько рядов. Всё это в меню «Раскладка» справа в заголовке.
- **Режим Zen** (`Ctrl+K`, затем `Z`): на экране только текст, `Esc Esc` возвращает окно.
- **Вкладка-просмотр**: щелчок в дереве открывает файл во временной вкладке, двойной щелчок или правка оставляют её. **Закреплённые вкладки** всегда слева, **открытые редакторы** списком над папкой.
- **Одна нижняя панель**: проблемы всех открытых файлов, вывод, терминал, результаты поиска, SQL и журнал ошибок.
- **Строка состояния** отвечает на щелчок: ветка Git, ошибки, база, отступы, кодировка (сохранить в… или открыть заново как…), концы строк, язык, масштаб.
- **Папка следует за файлом**: файл из Проводника открывает слева папку своего проекта, а имя папки над деревом переключает между недавними папками. Если уже открыта другая копия того же файла (сайт и папка GitHub), программа об этом скажет.
- **Страница приветствия** с недавними папками и пошаговыми руководствами. **Настройки во вкладке** с поиском, списком изменённого и значениями для одной папки.
- **Вкладки, которые ничего не теряют**: несохранённые тексты сами возвращаются после перезапуска.
- **Подсветка и сворачивание** больше чем для 30 языков: PHP с HTML, CSS и JS внутри, SQL, Python, C#, C++, JSON, XML, INI, BAT, PowerShell и другие.
- **Поиск и замена** с регулярными выражениями: в тексте, в выделенном, во всех вкладках, в папке.
- **Кодировки**: UTF-8 с BOM и без, UTF-16, Windows-1251, KOI8, OEM 866 и другие. Определяются сами. Если символ в кодировку не помещается, программа предупредит до записи.
- **Файлы на сервере** по SFTP, FTP + TLS и FTP: открыть, поправить, сохранить. Чужие правки не затираются, пароли шифрует Windows.
- **Сравнение** двух текстов рядом: с другой вкладкой, с диском, с сервером, с коммитом, с прежней версией. Отличия переносятся кнопкой.
- **Git**: изменённые файлы, коммит, push и pull, ветки. **История файла**: копия перед каждым сохранением.
- **PHP**: параметры функций при наборе (из вашего `php.exe`), `F12` к объявлению, `Shift+F12` где используется, проверка всей папки, переменные, которым нигде не дали значения, и переменные, которые задали, но не читают, вызовы функций с неверным числом параметров.
- **Базы MySQL и MariaDB**: таблицы в боковой панели, правка строк, фильтр, CSV. Запрос из файла `.sql` выполняет `Ctrl+Enter`. Если база открыта только на сервере, соединение идёт через SSH.
- **Имена из базы при наборе**: в запросе внутри строки PHP или в файле `.sql` после `FROM` видны таблицы базы, после `u.` колонки таблицы `u`. Понимает `TABLE_PREFIX."users"` и `$db->simple_select()` из MyBB.
- **Просмотр `.torrent`**: имя, размер, файлы деревом, info hash, части, приватность. Announce, список трекеров, веб-сиды и комментарий можно поправить и сохранить, info hash не меняется. Magnet-ссылка одной кнопкой.
- **Окно поиска как в Notepad++** (`Ctrl+F`, `Ctrl+H`, `Ctrl+Shift+F`): найти, заменить, найти в файлах, пометить; обратное направление, зацикленный поиск, расширенный режим (`\n`, `\t`, `\x…`), регулярные выражения, прозрачность. Прежняя панель над текстом включается в настройках.
- **Резервная копия базы** в `.sql` или `.sql.gz` и загрузка обратно. Перед загрузкой программа покажет, какие таблицы заменятся, и сама сохранит прежнее состояние.
- **Почему запрос медленный** `Ctrl+Alt+E`: план запроса понятными словами и готовая команда для недостающего индекса. Работает и для запроса внутри строки PHP.
- **Проверка безопасности PHP**: где данные из `$_GET`, `$_POST`, cookie попадают в SQL, на страницу, в файлы и команды без защиты.
- **Запрос к сайту** `Ctrl+Alt+H`: GET и POST с параметрами, заголовками и cookie. Ответ `announce.php` показан разобранным, с адресами пиров.
- **Поиск на сервере** через SSH без скачивания файлов. **Свои сочетания клавиш**.
- **Подсказки по классам PHP**: после `$db->` и `Torrent::` видны методы именно этого класса, `F12` ведёт к ним.
- **Отправка на сервер** `Ctrl+Alt+U`: сравнивает папку с сервером, отправляет только изменённое, прежние версии сохраняет. **Терминал сервера** по SSH.
- **Журнал ошибок** с компьютера или сервера обновляется сам, щелчок открывает файл и строку.
- **Проекты** `Ctrl+Alt+O`: у каждой папки свои вкладки, точки останова и адрес сайта.
- **Конфликты Git** с кнопками «Моё», «Их», «Оба», сравнение языковых файлов, список TODO, проверка регулярок через PCRE вашего PHP, орфография (русский и английский), картинки во вкладке.
- **Отладчик PHP** (нужен Xdebug): точки останова щелчком по номеру строки, шаги, значения переменных, вызовы, слежение за выражениями.
- **Сайт одной кнопкой**: `Ctrl+F5` запускает встроенный сервер PHP и открывает страницу в браузере. Можно указать адрес своего сервера.
- **Терминал** внизу: PowerShell, cmd, Git Bash, сразу в папке проекта.
- **Быстро открыть файл** `Ctrl+P`, **все команды** `F1`: по нескольким буквам, даже в чужой раскладке.
- **Переименовать везде** `Shift+F6`: список мест с галочками до замены. **Порядок в коде** `Shift+Alt+F`: отступы и пробелы в PHP, JS, TS, CSS, JSON, C#, Java, C++.
- **Emmet** (`ul>li*5` и Tab), **цветные пары скобок**, заголовок функции остаётся сверху при прокрутке, автор строки из Git.
- **Нейросеть на своём компьютере** (Unsloth Desktop, LM Studio, Ollama, llama.cpp): предлагает продолжение и отвечает на вопросы про код. Без интернета и платы.
- **Сниппеты** (`fore` и Tab), **макросы**, **цвет** под `#d4453c` и его выбор, **просмотр Markdown**, печать и экспорт в HTML.
- **Проверка ошибок** прямо в тексте: PHP (через ваш `php.exe`), JavaScript (через Node.js, если он установлен), JSON, XML, CSS и HTML. Ошибка подчёркнута, `F8` ведёт к следующей.
- **Правка**: несколько курсоров, выделение столбцом, сортировка и чистка строк, подсказка слов, парные скобки, комментарии, закладки.
- **Окно**: дерево папки, список функций, карта документа, разделение на две половины, цветные полоски у изменённых строк.
- **10 тем** и свои темы в файлах JSON. По желанию классические меню и панель значков.
- Пункт «Открыть в ArtCore Notepad» в Проводнике, русский и английский интерфейс, автообновление, переносная версия.

## Установка

`ArtCoreNotepad-Setup-x.y.z.exe` или `ArtCoreNotepad-portable.zip` со страницы [Releases](https://github.com/Ruf790/artcore-notepad/releases). Нужна Windows 10 или 11 x64, больше ничего ставить не надо.

Настройки, вкладки и несохранённые тексты лежат в `%APPDATA%\ArtCoreNotepad`, у переносной версии в папке `Data` рядом с программой.

## Клавиши

| | | | |
|---|---|---|---|
| Ctrl+N, O, S | новый, открыть, сохранить | Ctrl+D | дублировать строку |
| Ctrl+W, Ctrl+Shift+T | закрыть, вернуть вкладку | Ctrl+Shift+L | удалить строку |
| Ctrl+F, H | найти, заменить | Ctrl+Shift+↑ ↓ | переместить строку |
| Ctrl+Shift+F | найти в файлах | Ctrl+Q | закомментировать |
| F3, Shift+F3 | дальше, назад | Ctrl+F2, F2 | закладка, к следующей |
| Ctrl+G | к строке | Ctrl+Alt+D | курсор на следующем совпадении |
| F8, Shift+F8 | следующая, предыдущая ошибка | Ctrl+E | боковая панель |
| F12, Alt+← | к объявлению функции, назад | Ctrl+Alt+C | сравнить |
| Ctrl+Shift+R, P | записать, повторить макрос | Ctrl+F1 | справка PHP |
| Ctrl+P, F1 | открыть файл, все команды | Ctrl+` | терминал |
| Alt+F12, F12 | код функции под строкой, перейти к ней | Alt+F5 | следующее изменение |
| Ctrl+K Z | режим Zen | Ctrl+E | боковая панель |
| Ctrl+F5 | сайт в браузере | Shift+F6 | переименовать везде |
| F5, F9 | отладка, точка останова | Shift+Alt+F | привести в порядок |
| F10, F11 | следующая строка, войти в функцию | Alt+\\, Ctrl+Alt+A | предложение модели, вопрос о коде |
| Ctrl+Alt+E | почему запрос медленный | Ctrl+Alt+H | запрос к сайту |
| Ctrl+Shift+I | изменить код моделью | Ctrl+Shift+J | GitHub |
| Ctrl+Alt+M, V | в функцию, в переменную | Ctrl+Shift+H | история Git |
| Ctrl+Shift+V | история буфера обмена | Alt+C | пронумеровать |
| Alt+мышь | выделение столбцом | Ctrl+щелчок | ещё один курсор |

## Сборка

`build.bat` (.NET SDK 8 и Inno Setup 6): тесты ядра, сборка, самопроверка готовой программы, установщик. GitHub Actions делает то же на каждый push.

---

## English

New in 4.2: the folder in the panel follows a file opened from Explorer, its name switches between recent folders, and a second copy of a file that is already open (the site and its GitHub folder) is announced.

New in 4.1: GitHub as a whole. Sign in with the browser, clone a project of yours or any address, publish a folder (it is searched for passwords, keys and database dumps before anything goes out, the history of commits too), make pull requests and talk about them, issues, releases with files and the state of their build.

New in 4.0: how often a function is used stands over it, the meaning of values behind a call; HTML tags close and are renamed in pairs; conditional breakpoints and ones that only write values; code changed by a local model with both versions side by side, commit messages by the same model; GitHub pull requests with their changes, builds and the Merge button.

New in 3.9: JavaScript and CSS work like PHP (F12 from onclick to the function, from a class to its rule, usages, unused CSS classes); the whole Git history with branches, undo, revert, cherry-pick, merge and stash; PHP refactoring (extract a function or a variable, a PHPDoc stub); a check for a version of PHP from 7.4 to 8.5; comparison of two folders; numbering, clipboard history, a HEX view and .editorconfig.

A PHP scratch that runs a few lines at once, a search for unused functions, files and translations, missing translations added to all languages in one step. Cursors at all matches, a commit of a single changed place, your own commands that pass the selected text through a program. The description of a function on hover (PHPDoc), its code under the line with Alt+F12, a strip with the changes since the last commit that shows the old text and puts it back. Search in the title bar (files, commands, lines, functions, text in all files), a free layout (side panel left or right, lower panel at the bottom, on the right or hidden, the menu in the title bar, tabs in several rows), a Zen mode, preview and pinned tabs, a list of open editors, one panel for problems of all open files, output, terminal, search results, SQL and the error log, a status bar that answers clicks, a welcome page with walkthroughs, settings in a tab with a search and values for one folder. Tabs that keep unsaved texts between starts, highlighting and folding for 30+ languages, find and replace with regular expressions (text, tabs, folder), encodings with detection (UTF-8, UTF-16, Windows-1251, KOI8, OEM 866 …), multiple cursors and column selection, line tools, word completion, error checking (PHP through your `php.exe`, JavaScript through Node.js, JSON, XML, CSS, HTML), bookmarks, files on servers over SFTP, FTP + TLS and FTP, side-by-side comparing, Git (changes, commit, push, pull), file history, PHP help (parameters, go to declaration, check of a whole folder, unset variables), MySQL and MariaDB (tables, editing, queries with Ctrl+Enter, through SSH), names of tables and columns while a query is typed (also in PHP strings, MyBB TABLE_PREFIX), a .torrent viewer that edits trackers and comment without changing the info hash, unread variables and calls with a wrong number of arguments, backup and restore of databases, slow queries explained in plain words with the missing index, a security check of PHP (what visitors send followed to SQL, the page, files and commands), requests to a site with tracker answers decoded, search on a server over SSH, your own shortcuts, members of PHP classes while typing, sending a folder to a server, an SSH terminal, a live error log, projects, Git conflicts, language file comparison, TODO list, regular expression tester, spelling (Russian, English), pictures in a tab, a PHP debugger (Xdebug), the site on PHP's own server with one key, a terminal, a command palette and quick open, renaming across the project, formatting, Emmet, coloured brackets, sticky headers, Git blame, code suggestions from a model on your own computer, snippets, macros, CSS colours, Markdown preview, printing, folder tree, list of functions, document map, split window, 10 themes plus your own in JSON, Russian and English, installer and portable version. Windows 10 / 11 x64.

Licence: GNU GPL v3. Third-party parts: [THIRD-PARTY.md](THIRD-PARTY.md).
