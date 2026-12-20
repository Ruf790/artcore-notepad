# ArtCore Notepad

Быстрый редактор текста и кода для Windows. Программа семейства ArtCore, рядом с Client, Player, Music, Convert, Sound и Browser.

*A quick text and code editor for Windows. English below.*

![Тёмная тема](docs/dark.png)

![Ошибка в PHP](docs/errors.png)

![Светлая тема с классической панелью](docs/classic.png)

![Сравнение](docs/compare.png)

## Возможности

- **Вкладки, которые ничего не теряют**: несохранённые тексты сами возвращаются после перезапуска.
- **Подсветка и сворачивание** больше чем для 30 языков: PHP с HTML, CSS и JS внутри, SQL, Python, C#, C++, JSON, XML, INI, BAT, PowerShell и другие.
- **Поиск и замена** с регулярными выражениями: в тексте, в выделенном, во всех вкладках, в папке.
- **Кодировки**: UTF-8 с BOM и без, UTF-16, Windows-1251, KOI8, OEM 866 и другие. Определяются сами. Если символ в кодировку не помещается, программа предупредит до записи.
- **Файлы на сервере** по SFTP, FTP + TLS и FTP: открыть, поправить, сохранить. Чужие правки не затираются, пароли шифрует Windows.
- **Сравнение** двух текстов рядом: с другой вкладкой, с диском, с сервером, с коммитом, с прежней версией. Отличия переносятся кнопкой.
- **Git**: изменённые файлы, коммит, push и pull, ветки. **История файла**: копия перед каждым сохранением.
- **PHP**: параметры функций при наборе (из вашего `php.exe`), `F12` к объявлению, `Shift+F12` где используется, проверка всей папки, переменные, которым нигде не дали значения.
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
| Alt+мышь | выделение столбцом | Ctrl+щелчок | ещё один курсор |

## Сборка

`build.bat` (.NET SDK 8 и Inno Setup 6): тесты ядра, сборка, самопроверка готовой программы, установщик. GitHub Actions делает то же на каждый push.

---

## English

Tabs that keep unsaved texts between starts, highlighting and folding for 30+ languages, find and replace with regular expressions (text, tabs, folder), encodings with detection (UTF-8, UTF-16, Windows-1251, KOI8, OEM 866 …), multiple cursors and column selection, line tools, word completion, error checking (PHP through your `php.exe`, JavaScript through Node.js, JSON, XML, CSS, HTML), bookmarks, files on servers over SFTP, FTP + TLS and FTP, side-by-side comparing, Git (changes, commit, push, pull), file history, PHP help (parameters, go to declaration, check of a whole folder, unset variables), snippets, macros, CSS colours, Markdown preview, printing, folder tree, list of functions, document map, split window, 10 themes plus your own in JSON, Russian and English, installer and portable version. Windows 10 / 11 x64.

Licence: GNU GPL v3. Third-party parts: [THIRD-PARTY.md](THIRD-PARTY.md).
