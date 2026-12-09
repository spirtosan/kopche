// Kopche PC editor (M8). Talks to the agent on this PC only (loopback), with the same editor requests the phone
// sends (docs/protocol.md §5.4). Nothing here changes a key by itself: every change goes to the PC, which writes the
// layout file; the page redraws from the layout the PC sends back (same path the phones get).
"use strict";

// settings.json "language" reaches the page as ?lang= (from the tray link); otherwise the browser's language.
const LANG = ((wanted) => ["en", "bg", "ru"].find((l) => wanted.startsWith(l)) || "en")(
  (new URLSearchParams(location.search).get("lang") || navigator.language || "en").toLowerCase());
const TEXT = {
  en: {
    title: "Edit keys", screen: "Screen", undo: "Undo", name: "Name", shortName: "Short name on the key", shortNote: "Optional. Shown on the key instead of the name.", f11Note: "Games often take F11 (full screen), even with Ctrl or Shift held. Pick another key, for example F9.", icon: "Icon", picture: "Picture", noIcon: "None",
    color: "Colour", oncolor: "Colour when on", does: "What it does", save: "Save", cancel: "Cancel", delete: "Delete",
    newKey: "New key", editKey: "Edit key", searchIcon: "Search icons: mic, music, light…",
    searchAction: "Search actions…", nothing: "Nothing (a label only)", edit: "Edit", open: "Open folder", back: "Back",
    folder: "Folder", page: "Page", saved: "Saved", deleted: "Deleted — Ctrl+Z puts it back", moved: "Moved", undone: "Undone",
    help: "Click a key to change it · click an empty square to add one · drag a key onto another to swap, onto a folder to put it inside, onto a tab or page to move it there · right-click keys, tabs and pages for more · Ctrl+C / Ctrl+V copy a key · Delete removes · Ctrl+Z undoes",
    setTw: "Twitch stream info", setTwIntro: "For the «Twitch: game and title» keys. Kopche needs a Twitch app of your own (free, 2 minutes): at dev.twitch.tv → Your Console → Applications → Register, name it e.g. «Kopche for me», OAuth Redirect URL http://localhost, Category «Other», Client Type «Public». Paste its Client ID here, then log in. Your login stays on this PC only: it is never in restore points or exports.", setTwClient: "Client ID", setTwLogin: "Log in to Twitch", setTwLogout: "Log out", setTwCode: "On any device, open {0} and type this code, then press Authorize:", setTwAs: "Logged in as {0}", setTwNow: "Now on Twitch: {0} — «{1}»", setTwNoClient: "Paste the Client ID first", setTwSaved: "Saved", setChat: "Chat tab", setChatIntro: "The phone's chat tab shows the chat of this Twitch channel (read only, no login). Type the name as in twitch.tv/name, or paste the link.", setChatChannel: "Twitch channel", setChatSaved: "Chat channel saved", setChatStatus: {"live": "Reading the chat", "connecting": "Connecting…", "error": "Can't reach Twitch (no internet?). Trying again…", "no-channel": "No channel set yet", "off": "Not reading: there is no chat tab yet. Add one with the chat button next to the tabs (or from the phone)."}, chatTabHelp: "Add a chat tab: the phone shows your Twitch chat there", chatTabHere: "This is the chat tab. The phone shows the Twitch chat here, without keys. Channel:", chatNoChannel: "not set", chatSettings: "Chat settings",
    tabHelp: "Right-click: rename, programs that open it, move, delete", pageHelp: "Right-click: rename, move, delete", newTab: "New tab", newPage: "New page",
    newFolder: "New folder", steps: "Steps (one after another)", moreSteps: "+ Add another step", addStep: "+ Add a step…", waitStep: "Wait", seconds: "Seconds", sec: "s", keptStep: "A built-in step: it stays as it is (you can move or remove it).", stepUp: "Move up", stepDown: "Move down", stepRemove: "Remove step", stepsNote: "This key runs several steps, one after another. Click a step to change it.", copy: "Copy", paste: "Paste", copied: "Copied — Ctrl+V or right-click puts a copy on any page", pasted: "Pasted", moveTo: "Move to…", renameTab: "Name and icon", moveLeft: "Move left", moveRight: "Move right",
    deleteTab: "Delete tab", confirmTab: "Delete the tab \"{0}\" with all its keys? (Ctrl+Z brings it back)", renamePage: "Rename page",
    tabApps: "Opens when…", tabAppsTitle: "Programs that open «{0}»", tabAppsIntro: "When one of these programs comes to the front on the PC, the phone opens this tab. The phone must follow programs: on the phone, Settings → Follow the app in front on the PC (Off at first).", tabAppsNone: "No program opens this tab yet.", tabAppsRunning: "Running now — click one to add it", tabAppsOn: "opens {0}", tabAppsOwn: "Other program, e.g. RocketLeague.exe", tabAppsMove: "These programs open another tab now:\n{0}\n\nA program can open only one tab. Move them to «{1}»?", tabAppsRemove: "Remove",
    deletePage: "Delete page", confirmPage: "Delete this page with its keys? (Ctrl+Z brings it back)", optional: "(optional)", ok: "OK",
    phoneTabs: "An upright phone shows up to 3 tabs, sideways or on a tablet up to 6. Which ones: on the phone, Settings → This screen → Tabs at the top.",
    offline: "Kopche on this PC is not answering. Is it running? This page comes back by itself.",
    noSecret: "This page has expired (Kopche was restarted). Open it again from the tray icon: Kopche → Edit keys…",
    turnedOff: "turned off in Settings", phone: "Phone 5×3", smallTablet: "Small tablet 6×4", bigTablet: "Big tablet 7×5",
    kinds: {
      template: "This key is made from a ready-made recipe. Here you can change its name, icon and colours.",
      recipe: "This key runs several steps. Here you can change its name, icon and colours; the steps are in the layout file.",
      folder: "This key opens a folder. Double-click it to change the keys inside.",
      generated: "This key is made from an OBS scene. Rename or remove the scene in OBS.",
    },
    colors: { neutral: "None", red: "Red", green: "Green", amber: "Amber", blue: "Blue", purple: "Purple" },
    choose: "— choose —", online: "connected", inFolder: "In folder",
    obs: "OBS scenes", obsIntro: "Pick which OBS scene does each job. Go live, BRB and slot keys use these. Add your own slots (Gameplay, Just chatting…).", obsNone: "— not chosen —", obsClosed: "OBS is not connected: start OBS to pick from your scenes.", obsMissing: "OBS has no scene «{0}» now.", obsAdd: "Add slot", obsNewSlot: "New slot", obsRename: "Rename slot", obsConfirmDelete: "Delete the slot «{0}»? Keys using it will do nothing.", close: "Close",
    bkObs: "Include OBS scenes and settings", bkObsText: "Restore points you save by hand, exports and the weekly copy then also keep OBS: your scenes, profiles, the pictures the scenes use and your stream folder. Never the stream key. To put OBS back, close OBS first.", bkStream: "Stream folder (optional)", bkStreamSave: "Save folder", bkStreamSaved: "Saved", bkObsBadge: "+ OBS", bkObsRestore: "Put back OBS", bkObsConfirm: "Put back the OBS scenes and settings from «{0}»? OBS must be closed. The OBS files now are copied aside first.", bkObsDone: "OBS is back: {0} OBS files, {1} pictures, {2} stream folder files. The old files are in {3}.", bkObsFile: "Put back OBS from this file", bk: "Restore points", bkIntro: "Kopche saves your keys and settings by itself before you change them, and again 30 minutes after you stop. Go back to any point with Restore — the state before the restore is saved too, so a restore can be undone.", bkName: "Name (optional)", bkSave: "Save restore point", bkSaved: "Restore point saved", bkExport: "Export settings…", bkExportPoints: "Include restore points", bkImport: "Import settings…", bkList: "Saved points", bkEmpty: "No restore points yet. One is made by itself the first time you change something.", bkRestore: "Restore", bkRename: "Rename", bkConfirmRestore: "Go back to «{0}»? Your keys now are saved first, so you can undo this.", bkConfirmDelete: "Delete the restore point «{0}»?", bkConfirmImport: "Import these settings? Your keys and settings now are replaced (saved first as a restore point, so you can undo it). Paired phones stay paired.\n\n{0}", bkImportPoints: "Also add the restore points in the file ({0})?", bkOther: "from other PC", bkKept: "kept", bkRestored: "Settings were restored: {0}.", bkImported: "Settings were imported.", bkUndo: "Undo", bkUndone: "Restore undone",
    setObs: "OBS connection", setObsIntro: "How Kopche reaches OBS (in OBS: Tools → WebSocket Server Settings). For OBS on this PC the usual values just work.", setObsOn: "Connect to OBS", setObsOnText: "Off: OBS keys stay grey and Kopche never tries to reach OBS.", setObsHost: "Address", setObsPort: "Port", setObsPassword: "Password", setObsPwAuto: "Automatic (read from OBS on this PC)", setObsPwSaved: "Saved (hidden). Type to change it.", setObsPwForget: "Use automatic", setSave: "Save", setObsSaved: "OBS connection saved", setObsStatus: { connected: "Connected to OBS", "not-running": "OBS can't be reached (closed, or another address or port)", "auth-failed": "OBS refused the password", disabled: "Off" },
    setUsb: "USB cable", setUsbIntro: "A phone on a cable connects even without Wi-Fi. Kopche needs Google's small adb tool for it (the phone also needs USB debugging on: see the guide, \"USB cable\").", setUsbInstalled: "Ready: adb is installed on this PC ({0}).", setUsbKopche: "Ready: Kopche's copy of Google's adb {0}.", setUsbMissing: "Not set up yet. Wi-Fi works without it.", setUsbDownloading: "Downloading Google's adb…", setUsbOff: "Turned off in settings.json (autoAdbReverse).", setUsbGet: "Get Google's adb (about 8 MB)", setUsbConfirm: "Kopche will download Google's free adb tool (about 8 MB) from google.com and keep it for this PC only. Google's terms for it apply (developer.android.com). Download now?", setUsbDone: "The USB cable is ready. Plug in the phone.", setUsbTerms: "Google's terms",
    setStartTitle: "Start-up", setStart: "Start with Windows", setStartText: "Kopche starts by itself when you sign in to Windows. The same as the tick in the tray menu.", setStartNA: "This copy of Kopche can't change that (a test run).",
    setPort: "Deck port", setPortIntro: "The number phones connect to. Change it only if another program needs it (Kopche's own is 48200).", setPortWarn: "After a change, restart Kopche. Phones paired before remember the old number: pair them again (tray → Pair a phone…).", setPortReset: "Reset to default", setPortConfirm: "Change the deck port to {0}?\n\nPhones paired before will need to be paired again after the restart.", setPortSaved: "Port saved. Restart Kopche to use it.",
    impTitle: "Import", impReplace: "Replace everything", impReplaceText: "Your keys and settings now are replaced (saved first as a restore point, so you can undo it).", impAdd: "Add to mine", impAddText: "Tick the tabs and keys to take. Nothing of yours changes. A tab with a name you have comes in as \"Name (2)\".", impAddGo: "Add the ticked keys", impFolder: "folder, {0} keys", impNone: "Tick at least one tab.", impAdded: "Added: {0} tab(s), {1} key(s).", impCancel: "Cancel",
    set: "Settings", setRisky: "Risky actions", setRiskyIntro: "These are off at first. Turn one on only if you need it. It works at once, and phones update by themselves.", setAllow: "Allow «{0}»?\n\n{1}", setOn: "On: {0}", setOff: "Off: {0}", setLang: "Language", setLangNames: { auto: "Automatic (like Windows)", en: "English", bg: "Български", ru: "Русский" }, setLangNote: "Restart Kopche to use the new language.", setRestartTitle: "Restart Kopche", setRestartIntro: "Changed settings.json by hand (Notepad, Notepad++)? Restart Kopche to use it. Phones reconnect by themselves.", setRestart: "Restart Kopche", setRestarting: "Kopche is restarting…", setRestarted: "Kopche restarted",
    obsSlots: "What each job uses", obsKeys: "Scene keys on the deck", obsKeysNote: "Tick a scene to put its key in the next free square of the tab you have open ({0}). Untick to remove it. You can move it like any key.", obsGone: "Keys for scenes OBS no longer has", remove: "Remove",
    obsApp: "Program sounds for the stream", obsAppIntro: "One OBS source per program (Discord, Spotify, a browser…), so a \"Mute on stream\" key can take one program off the stream while you still hear it. The program doesn't have to run now.", obsAppCreate: "Create OBS audio sources for me…", obsAppRunning: "Running now", obsAppReady: "Often used", obsAppOther: "Other program", obsAppOwn: "e.g. Telegram.exe", obsAppBrowse: "Browse for .exe…", obsAppAdd: "Add", obsAppHas: "has a source", obsAppGo: "Create the sources", obsAppConfirm: "I will add these sources in OBS (in every scene):\n{0}\n\nand mute Desktop Audio (not delete it), so nothing is heard twice.\n\nOK?", obsAppDone: "Added: {0}. Desktop Audio is muted.", obsAppUndo: "Undo", obsAppUndone: "Taken back. Desktop Audio is as before.", obsAppNone: "Tick at least one program.", obsAppHave: "Programs with their own source:", obsAppClosed: "Open OBS first.",
    obsSrc: "Sources (Private from stream)", obsSrcIntro: "Which OBS source is your mic, your game, Discord, the camera… The keys Private chat, Work call and Hold to mute and the tile What the stream hears use them. They change OBS only: you and your friends still hear each other.", obsSrcMissing: "OBS has no source \"{0}\" now",
  },
  bg: {
    title: "Редактиране на бутони", screen: "Екран", undo: "Отменете", name: "Име", shortName: "Кратко име на бутона", shortNote: "По желание. Показва се на бутона вместо името.", f11Note: "Игрите често използват F11 (цял екран), дори с натиснати Ctrl или Shift. Изберете друг клавиш, например F9.", icon: "Икона", picture: "Картинка", noIcon: "Без",
    color: "Цвят", oncolor: "Цвят, когато е включен", does: "Какво прави", save: "Запазете", cancel: "Откажете", delete: "Изтрийте",
    newKey: "Нов бутон", editKey: "Промяна на бутон", searchIcon: "Търсете икони (англ.): mic, music…",
    searchAction: "Търсене на действие…", nothing: "Нищо (само надпис)", edit: "Променете", open: "Отворете папката", back: "Назад",
    folder: "Папка", page: "Страница", saved: "Запазено", deleted: "Изтрито — Ctrl+Z го връща", moved: "Преместено", undone: "Отменено",
    help: "Клик върху бутон — промяна · клик върху празно — нов бутон · завлачете бутон върху друг — размяна, върху папка — в папката, върху раздел или страница — премества го там · десен клик върху бутони, раздели и страници — още · Ctrl+C / Ctrl+V — копиране на бутон · Delete — изтриване · Ctrl+Z — отмяна",
    setTw: "Информация за стрийма в Twitch", setTwIntro: "За бутоните «Twitch: игра и заглавие». Kopche има нужда от ваше собствено приложение в Twitch (безплатно, 2 минути): в dev.twitch.tv → Your Console → Applications → Register, име напр. «Kopche for me», OAuth Redirect URL http://localhost, Category «Other», Client Type «Public». Поставете тук неговия Client ID и влезте. Входът остава само на този компютър: никога не е в точките за връщане или в изнесените файлове.", setTwClient: "Client ID", setTwLogin: "Влезте в Twitch", setTwLogout: "Излезте", setTwCode: "На което и да е устройство отворете {0}, напишете този код и натиснете Authorize:", setTwAs: "Влезли сте като {0}", setTwNow: "Сега в Twitch: {0} — «{1}»", setTwNoClient: "Първо поставете Client ID", setTwSaved: "Запазено", setChat: "Раздел за чат", setChatIntro: "Разделът за чат на телефона показва чата на този Twitch канал (само за четене, без вход). Напишете името както в twitch.tv/име или поставете връзката.", setChatChannel: "Twitch канал", setChatSaved: "Каналът за чата е запазен", setChatStatus: {"live": "Чатът се чете", "connecting": "Свързване…", "error": "Няма връзка с Twitch (няма интернет?). Опитва отново…", "no-channel": "Още няма зададен канал", "off": "Не се чете: още няма раздел за чат. Добавете го с бутона за чат до разделите (или от телефона)."}, chatTabHelp: "Добавете раздел за чат: телефонът показва там вашия Twitch чат", chatTabHere: "Това е разделът за чат. Телефонът показва тук Twitch чата, без бутони. Канал:", chatNoChannel: "не е зададен", chatSettings: "Настройки на чата",
    tabHelp: "Десен клик: преименуване, програми, които го отварят, местене, изтриване", pageHelp: "Десен клик: преименуване, местене, изтриване", newTab: "Нов раздел", newPage: "Нова страница",
    newFolder: "Нова папка", steps: "Стъпки (една след друга)", moreSteps: "+ Добавете още стъпка", addStep: "+ Добавете стъпка…", waitStep: "Изчакайте", seconds: "Секунди", sec: "с", keptStep: "Вградена стъпка: остава както е (може да се мести или маха).", stepUp: "Нагоре", stepDown: "Надолу", stepRemove: "Махнете стъпката", stepsNote: "Този бутон изпълнява няколко стъпки една след друга. Кликнете стъпка, за да я промените.", copy: "Копирайте", paste: "Поставете", copied: "Копирано — Ctrl+V или десен клик слага копие на всяка страница", pasted: "Поставено", moveTo: "Преместете в…", renameTab: "Име и икона", moveLeft: "Наляво", moveRight: "Надясно",
    deleteTab: "Изтрийте раздела", confirmTab: "Да изтрия ли раздела \"{0}\" с всичките му бутони? (Ctrl+Z го връща)", renamePage: "Преименувайте страницата",
    tabApps: "Отваря се, когато…", tabAppsTitle: "Програми, които отварят «{0}»", tabAppsIntro: "Когато една от тези програми излезе отпред на компютъра, телефонът отваря този раздел. Телефонът трябва да следва програмите: на телефона Настройки → Следвайте програмата отпред на компютъра (в началото е изключено).", tabAppsNone: "Още никоя програма не отваря този раздел.", tabAppsRunning: "Пуснати сега — кликнете програма, за да я добавите", tabAppsOn: "отваря {0}", tabAppsOwn: "Друга програма, напр. RocketLeague.exe", tabAppsMove: "Тези програми сега отварят друг раздел:\n{0}\n\nЕдна програма може да отваря само един раздел. Да ги преместя ли в «{1}»?", tabAppsRemove: "Махнете",
    deletePage: "Изтрийте страницата", confirmPage: "Да изтрия ли тази страница с бутоните ѝ? (Ctrl+Z я връща)", optional: "(по желание)", ok: "OK",
    phoneTabs: "Изправен телефон показва до 3 раздела, хоризонтален или таблет — до 6. Кои: на телефона, Настройки → Този екран → Раздели горе.",
    offline: "Kopche на този компютър не отговаря. Пуснат ли е? Страницата ще се върне сама.",
    noSecret: "Тази страница е изтекла (Kopche е рестартиран). Отворете я пак от иконата: Kopche → Редактирайте бутоните…",
    turnedOff: "изключено в Настройки", phone: "Телефон 5×3", smallTablet: "Малък таблет 6×4", bigTablet: "Голям таблет 7×5",
    kinds: {
      template: "Този бутон е направен от готова рецепта. Тук се сменят името, иконата и цветовете.",
      recipe: "Този бутон изпълнява няколко стъпки. Тук се сменят името, иконата и цветовете; стъпките са във файла с бутоните.",
      folder: "Този бутон отваря папка. Щракнете два пъти, за да промените бутоните в нея.",
      generated: "Този бутон идва от сцена в OBS. Преименувайте или махнете сцената в OBS.",
    },
    colors: { neutral: "Без", red: "Червен", green: "Зелен", amber: "Жълт", blue: "Син", purple: "Лилав" },
    choose: "— изберете —", online: "свързан", inFolder: "В папка",
    obs: "OBS сцени", obsIntro: "Изберете коя OBS сцена за какво е. Бутоните На живо, BRB и бутоните за слотове ги ползват. Добавете свои слотове (Игра, Разговор…).", obsNone: "— не е избрана —", obsClosed: "OBS не е свързан: пуснете OBS, за да изберете от сцените си.", obsMissing: "В OBS вече няма сцена «{0}».", obsAdd: "Добавете слот", obsNewSlot: "Нов слот", obsRename: "Преименувайте слота", obsConfirmDelete: "Да изтрия слота «{0}»? Бутоните, които го ползват, няма да правят нищо.", close: "Затворете",
    bkObs: "Включете сцените и настройките на OBS", bkObsText: "Точките, които запазите ръчно, експортите и седмичното копие тогава пазят и OBS: сцените, профилите, картинките в сцените и папката за стрийма. Никога ключа за стрийма. За да върнете OBS, първо затворете OBS.", bkStream: "Папка за стрийма (по желание)", bkStreamSave: "Запазете папката", bkStreamSaved: "Запазено", bkObsBadge: "+ OBS", bkObsRestore: "Върнете OBS", bkObsConfirm: "Да върнем ли сцените и настройките на OBS от «{0}»? OBS трябва да е затворен. Сегашните файлове на OBS първо се копират настрани.", bkObsDone: "OBS е върнат: {0} файла на OBS, {1} картинки, {2} файла от папката за стрийма. Старите файлове са в {3}.", bkObsFile: "Върнете OBS от този файл", bk: "Точки за връщане", bkIntro: "Kopche сам запазва бутоните и настройките преди да ги промените и пак 30 минути след като спрете. Върнете се към която и да е точка с „Върнете“ — състоянието преди връщането също се запазва, така че връщането може да се отмени.", bkName: "Име (по желание)", bkSave: "Запазете точка за връщане", bkSaved: "Точката за връщане е запазена", bkExport: "Изнесете настройките…", bkExportPoints: "С точките за връщане", bkImport: "Внесете настройки…", bkList: "Запазени точки", bkEmpty: "Още няма точки. Първата се прави сама, щом промените нещо.", bkRestore: "Върнете", bkRename: "Преименувайте", bkConfirmRestore: "Да се върна ли към «{0}»? Сегашните бутони се запазват първо, така че може да отмените.", bkConfirmDelete: "Да изтрия ли точката «{0}»?", bkConfirmImport: "Да внеса ли тези настройки? Сегашните бутони и настройки се заменят (първо се запазват като точка, така че може да отмените). Сдвоените телефони остават сдвоени.\n\n{0}", bkImportPoints: "Да добавя ли и точките за връщане от файла ({0})?", bkOther: "от друг компютър", bkKept: "пази се", bkRestored: "Настройките са възстановени: {0}.", bkImported: "Настройките са внесени.", bkUndo: "Отменете", bkUndone: "Връщането е отменено",
    setObs: "Връзка с OBS", setObsIntro: "Как Kopche стига до OBS (в OBS: Tools → WebSocket Server Settings). За OBS на този компютър обичайните стойности просто работят.", setObsOn: "Свързвайте се с OBS", setObsOnText: "Изключено: бутоните за OBS остават сиви и Kopche не търси OBS.", setObsHost: "Адрес", setObsPort: "Порт", setObsPassword: "Парола", setObsPwAuto: "Автоматично (чете се от OBS на този компютър)", setObsPwSaved: "Запазена (скрита). Напишете нова, за да я смените.", setObsPwForget: "Автоматично", setSave: "Запазете", setObsSaved: "Връзката с OBS е запазена", setObsStatus: { connected: "Свързан с OBS", "not-running": "OBS не се открива (затворен е или адресът или портът е друг)", "auth-failed": "OBS отказа паролата", disabled: "Изключено" },
    setUsb: "USB кабел", setUsbIntro: "Телефон на кабел се свързва и без Wi-Fi. За това Kopche ползва малкия инструмент adb на Google (на телефона трябва и „Отстраняване на грешки през USB“: вижте ръководството, „USB кабел“).", setUsbInstalled: "Готово: adb е инсталиран на компютъра ({0}).", setUsbKopche: "Готово: копието на Kopche на adb от Google {0}.", setUsbMissing: "Още не е настроено. Wi-Fi работи и без него.", setUsbDownloading: "Изтегля се adb от Google…", setUsbOff: "Изключено в settings.json (autoAdbReverse).", setUsbGet: "Изтеглете adb от Google (около 8 MB)", setUsbConfirm: "Kopche ще изтегли безплатния инструмент adb на Google (около 8 MB) от google.com и ще го пази само за този компютър. Важат условията на Google за него (developer.android.com). Да се изтегли ли сега?", setUsbDone: "USB кабелът е готов. Включете телефона.", setUsbTerms: "Условията на Google",
    setStartTitle: "Пускане", setStart: "Стартиране с Windows", setStartText: "Kopche тръгва сам, когато влезете в Windows. Същото като отметката в менюто в трея.", setStartNA: "Това копие на Kopche не може да го промени (тестово пускане).",
    setPort: "Порт за пултовете", setPortIntro: "Числото, към което се свързват телефоните. Сменете го само ако друга програма се нуждае от него (на Kopche е 48200).", setPortWarn: "След смяна рестартирайте Kopche. Сдвоените преди това телефони помнят старото число: сдвоете ги отново (трей → Сдвоете телефон…).", setPortReset: "Върнете по подразбиране", setPortConfirm: "Да сменя ли порта на {0}?\n\nСдвоените преди това телефони трябва да се сдвоят отново след рестарта.", setPortSaved: "Портът е запазен. Рестартирайте Kopche, за да се използва.",
    impTitle: "Внасяне", impReplace: "Заменете всичко", impReplaceText: "Сегашните ви бутони и настройки се заменят (първо се пазят като точка за връщане, така че може да се отмени).", impAdd: "Добавете към моите", impAddText: "Отметнете кои раздели и бутони да вземете. Вашите не се променят. Раздел с име, което вече имате, идва като „Име (2)“.", impAddGo: "Добавете отметнатите", impFolder: "папка, {0} бутона", impNone: "Отметнете поне един раздел.", impAdded: "Добавени: раздели {0}, бутони {1}.", impCancel: "Отказ",
    set: "Настройки", setRisky: "Рискови действия", setRiskyIntro: "В началото са изключени. Включете някое само ако ви трябва. Действа веднага, а телефоните се обновяват сами.", setAllow: "Да разреша ли «{0}»?\n\n{1}", setOn: "Включено: {0}", setOff: "Изключено: {0}", setLang: "Език", setLangNames: { auto: "Автоматично (като Windows)", en: "English", bg: "Български", ru: "Русский" }, setLangNote: "Рестартирайте Kopche, за да се смени езикът.", setRestartTitle: "Рестартирайте Kopche", setRestartIntro: "Променихте settings.json на ръка (Notepad, Notepad++)? Рестартирайте Kopche, за да се приложи. Телефоните се свързват сами.", setRestart: "Рестартирайте Kopche", setRestarting: "Kopche се рестартира…", setRestarted: "Kopche се рестартира",
    obsSlots: "Коя сцена за какво", obsKeys: "Бутони за сцени", obsKeysNote: "Отметнете сцена, за да сложите бутона й на първото свободно място в отворения раздел ({0}). Махнете отметката, за да го премахнете. Местите го като всеки бутон.", obsGone: "Бутони за сцени, които вече ги няма в OBS", remove: "Премахнете",
    obsApp: "Звук на програмите за стрийма", obsAppIntro: "По един източник в OBS за всяка програма (Discord, Spotify, браузър…), за да може бутон „Заглушете в стрийма“ да махне една програма от стрийма, а вие пак да я чувате. Програмата не трябва да е пусната сега.", obsAppCreate: "Създайте аудио източници в OBS…", obsAppRunning: "Пуснати сега", obsAppReady: "Често ползвани", obsAppOther: "Друга програма", obsAppOwn: "напр. Telegram.exe", obsAppBrowse: "Изберете .exe…", obsAppAdd: "Добавете", obsAppHas: "има източник", obsAppGo: "Създайте източниците", obsAppConfirm: "Ще добавя тези източници в OBS (във всяка сцена):\n{0}\n\nи ще заглуша Desktop Audio (без да го трия), за да не се чува нищо два пъти.\n\nДобре ли е?", obsAppDone: "Добавени: {0}. Desktop Audio е заглушен.", obsAppUndo: "Отменете", obsAppUndone: "Върнато е. Desktop Audio е както преди.", obsAppNone: "Отметнете поне една програма.", obsAppHave: "Програми със собствен източник:", obsAppClosed: "Първо отворете OBS.",
    obsSrc: "Източници (Лично, не за стрийма)", obsSrcIntro: "Кой източник в OBS е микрофонът, играта, Discord, камерата… Бутоните Личен разговор, Служебен разговор и Задръжте за тишина и плочката Какво чува стриймът ги ползват. Променят само OBS: вие и приятелите ви продължавате да се чувате.", obsSrcMissing: "В OBS вече няма източник „{0}“",
  },
  ru: {
    title: "Редактирование кнопок", screen: "Экран", undo: "Отменить", name: "Название", shortName: "Короткое название на кнопке", shortNote: "Необязательно. Показывается на кнопке вместо названия.", f11Note: "Игры часто забирают F11 (полный экран), даже с зажатыми Ctrl или Shift. Выберите другую клавишу, например F9.", icon: "Значок", picture: "Картинка", noIcon: "Без",
    color: "Цвет", oncolor: "Цвет, когда включено", does: "Что делает", save: "Сохранить", cancel: "Отмена", delete: "Удалить",
    newKey: "Новая кнопка", editKey: "Изменение кнопки", searchIcon: "Поиск значков (англ.): mic, music…",
    searchAction: "Поиск действия…", nothing: "Ничего (только надпись)", edit: "Изменить", open: "Открыть папку", back: "Назад",
    folder: "Папка", page: "Страница", saved: "Сохранено", deleted: "Удалено — Ctrl+Z вернёт", moved: "Перемещено", undone: "Отменено",
    help: "Щелчок по кнопке — изменить · щелчок по пустой клетке — новая кнопка · перетащите кнопку на другую — поменять местами, на папку — положить в папку, на вкладку или страницу — переместить туда · правый щелчок по кнопкам, вкладкам и страницам — ещё · Ctrl+C / Ctrl+V — копировать кнопку · Delete — удалить · Ctrl+Z — отменить",
    setTw: "Информация о стриме в Twitch", setTwIntro: "Для кнопок «Twitch: игра и название». Kopche нужно ваше собственное приложение Twitch (бесплатно, 2 минуты): на dev.twitch.tv → Your Console → Applications → Register, имя например «Kopche for me», OAuth Redirect URL http://localhost, Category «Other», Client Type «Public». Вставьте сюда его Client ID и войдите. Вход остаётся только на этом компьютере: его никогда нет в точках восстановления и в экспорте.", setTwClient: "Client ID", setTwLogin: "Войти в Twitch", setTwLogout: "Выйти", setTwCode: "На любом устройстве откройте {0}, введите этот код и нажмите Authorize:", setTwAs: "Вы вошли как {0}", setTwNow: "Сейчас в Twitch: {0} — «{1}»", setTwNoClient: "Сначала вставьте Client ID", setTwSaved: "Сохранено", setChat: "Вкладка чата", setChatIntro: "Вкладка чата на телефоне показывает чат этого канала Twitch (только чтение, без входа). Введите имя как в twitch.tv/имя или вставьте ссылку.", setChatChannel: "Канал Twitch", setChatSaved: "Канал чата сохранён", setChatStatus: {"live": "Чат читается", "connecting": "Подключение…", "error": "Нет связи с Twitch (нет интернета?). Пробует снова…", "no-channel": "Канал ещё не задан", "off": "Не читается: вкладки чата ещё нет. Добавьте её кнопкой чата рядом с вкладками (или с телефона)."}, chatTabHelp: "Добавить вкладку чата: телефон покажет там ваш чат Twitch", chatTabHere: "Это вкладка чата. Телефон показывает здесь чат Twitch, без кнопок. Канал:", chatNoChannel: "не задан", chatSettings: "Настройки чата",
    tabHelp: "Правый щелчок: переименовать, программы, которые её открывают, переместить, удалить", pageHelp: "Правый щелчок: переименовать, переместить, удалить", newTab: "Новая вкладка", newPage: "Новая страница",
    newFolder: "Новая папка", steps: "Шаги (один за другим)", moreSteps: "+ Добавить ещё шаг", addStep: "+ Добавить шаг…", waitStep: "Подождать", seconds: "Секунды", sec: "с", keptStep: "Встроенный шаг: остаётся как есть (его можно переместить или убрать).", stepUp: "Выше", stepDown: "Ниже", stepRemove: "Убрать шаг", stepsNote: "Эта кнопка выполняет несколько шагов один за другим. Щёлкните шаг, чтобы изменить его.", copy: "Копировать", paste: "Вставить", copied: "Скопировано — Ctrl+V или правый щелчок вставит копию на любую страницу", pasted: "Вставлено", moveTo: "Переместить в…", renameTab: "Название и значок", moveLeft: "Влево", moveRight: "Вправо",
    deleteTab: "Удалить вкладку", confirmTab: "Удалить вкладку «{0}» со всеми её кнопками? (Ctrl+Z вернёт её)", renamePage: "Переименовать страницу",
    tabApps: "Открывается, когда…", tabAppsTitle: "Программы, которые открывают «{0}»", tabAppsIntro: "Когда одна из этих программ выходит на передний план на компьютере, телефон открывает эту вкладку. Телефон должен следовать за программами: на телефоне Настройки → Следовать за программой на переднем плане компьютера (сначала выключено).", tabAppsNone: "Пока ни одна программа не открывает эту вкладку.", tabAppsRunning: "Запущены сейчас — щёлкните программу, чтобы добавить", tabAppsOn: "открывает {0}", tabAppsOwn: "Другая программа, напр. RocketLeague.exe", tabAppsMove: "Эти программы сейчас открывают другую вкладку:\n{0}\n\nПрограмма может открывать только одну вкладку. Перенести их в «{1}»?", tabAppsRemove: "Убрать",
    deletePage: "Удалить страницу", confirmPage: "Удалить эту страницу с её кнопками? (Ctrl+Z вернёт её)", optional: "(необязательно)", ok: "OK",
    phoneTabs: "Телефон в вертикальном положении показывает до 3 вкладок, в горизонтальном или планшет — до 6. Какие — на телефоне: Настройки → Этот экран → Вкладки сверху.",
    offline: "Kopche на этом компьютере не отвечает. Он запущен? Страница вернётся сама.",
    noSecret: "Эта страница устарела (Kopche был перезапущен). Откройте её снова со значка: Kopche → Редактировать кнопки…",
    turnedOff: "выключено в Настройках", phone: "Телефон 5×3", smallTablet: "Маленький планшет 6×4", bigTablet: "Большой планшет 7×5",
    kinds: {
      template: "Эта кнопка сделана из готового рецепта. Здесь можно изменить её название, значок и цвета.",
      recipe: "Эта кнопка выполняет несколько шагов. Здесь можно изменить название, значок и цвета; шаги — в файле с кнопками.",
      folder: "Эта кнопка открывает папку. Дважды щёлкните, чтобы изменить кнопки внутри.",
      generated: "Эта кнопка берётся из сцены OBS. Переименуйте или удалите сцену в OBS.",
    },
    colors: { neutral: "Без", red: "Красный", green: "Зелёный", amber: "Жёлтый", blue: "Синий", purple: "Фиолетовый" },
    choose: "— выберите —", online: "подключён", inFolder: "В папке",
    obs: "OBS сцены", obsIntro: "Выберите, какая сцена OBS для чего. Их используют кнопки В эфир, BRB и кнопки слотов. Добавляйте свои слоты (Игра, Общение…).", obsNone: "— не выбрана —", obsClosed: "OBS не подключён: запустите OBS, чтобы выбрать из своих сцен.", obsMissing: "В OBS сейчас нет сцены «{0}».", obsAdd: "Добавить слот", obsNewSlot: "Новый слот", obsRename: "Переименовать слот", obsConfirmDelete: "Удалить слот «{0}»? Кнопки с ним перестанут что-либо делать.", close: "Закрыть",
    bkObs: "Включить сцены и настройки OBS", bkObsText: "Точки, сохранённые вручную, экспорт и еженедельная копия тогда хранят и OBS: сцены, профили, картинки из сцен и папку для стрима. Никогда — ключ стрима. Чтобы вернуть OBS, сначала закройте OBS.", bkStream: "Папка для стрима (по желанию)", bkStreamSave: "Сохранить папку", bkStreamSaved: "Сохранено", bkObsBadge: "+ OBS", bkObsRestore: "Вернуть OBS", bkObsConfirm: "Вернуть сцены и настройки OBS из «{0}»? OBS должен быть закрыт. Текущие файлы OBS сначала копируются в сторону.", bkObsDone: "OBS возвращён: файлов OBS: {0}, картинок: {1}, файлов из папки для стрима: {2}. Старые файлы — в {3}.", bkObsFile: "Вернуть OBS из этого файла", bk: "Точки восстановления", bkIntro: "Kopche сам сохраняет кнопки и настройки перед тем, как вы их меняете, и ещё раз через 30 минут после последнего изменения. Вернитесь к любой точке кнопкой «Вернуть» — состояние до возврата тоже сохраняется, так что возврат можно отменить.", bkName: "Название (необязательно)", bkSave: "Сохранить точку восстановления", bkSaved: "Точка восстановления сохранена", bkExport: "Экспорт настроек…", bkExportPoints: "С точками восстановления", bkImport: "Импорт настроек…", bkList: "Сохранённые точки", bkEmpty: "Точек пока нет. Первая появится сама, как только вы что-то измените.", bkRestore: "Вернуть", bkRename: "Переименовать", bkConfirmRestore: "Вернуться к «{0}»? Текущие кнопки сначала сохранятся, так что это можно отменить.", bkConfirmDelete: "Удалить точку «{0}»?", bkConfirmImport: "Импортировать эти настройки? Текущие кнопки и настройки будут заменены (сначала сохранятся как точка, так что можно отменить). Сопряжённые телефоны останутся сопряжёнными.\n\n{0}", bkImportPoints: "Добавить и точки восстановления из файла ({0})?", bkOther: "с другого ПК", bkKept: "хранится", bkRestored: "Настройки восстановлены: {0}.", bkImported: "Настройки импортированы.", bkUndo: "Отменить", bkUndone: "Возврат отменён",
    setObs: "Подключение к OBS", setObsIntro: "Как Kopche находит OBS (в OBS: Tools → WebSocket Server Settings). Для OBS на этом компьютере обычные значения просто работают.", setObsOn: "Подключаться к OBS", setObsOnText: "Выключено: кнопки OBS серые, и Kopche не ищет OBS.", setObsHost: "Адрес", setObsPort: "Порт", setObsPassword: "Пароль", setObsPwAuto: "Автоматически (берётся из OBS на этом компьютере)", setObsPwSaved: "Сохранён (скрыт). Введите новый, чтобы сменить.", setObsPwForget: "Автоматически", setSave: "Сохранить", setObsSaved: "Подключение к OBS сохранено", setObsStatus: { connected: "Подключено к OBS", "not-running": "OBS не найден (закрыт, или другой адрес или порт)", "auth-failed": "OBS не принял пароль", disabled: "Выключено" },
    setUsb: "USB-кабель", setUsbIntro: "Телефон на кабеле подключается и без Wi-Fi. Для этого Kopche нужен небольшой инструмент Google adb (на телефоне также нужна «Отладка по USB»: см. руководство, «USB-кабель»).", setUsbInstalled: "Готово: adb установлен на этом ПК ({0}).", setUsbKopche: "Готово: копия Kopche инструмента Google adb {0}.", setUsbMissing: "Ещё не настроено. Wi-Fi работает и без этого.", setUsbDownloading: "Загружается adb от Google…", setUsbOff: "Выключено в settings.json (autoAdbReverse).", setUsbGet: "Загрузить adb от Google (около 8 МБ)", setUsbConfirm: "Kopche загрузит бесплатный инструмент Google adb (около 8 МБ) с google.com и сохранит его только для этого ПК. Для него действуют условия Google (developer.android.com). Загрузить сейчас?", setUsbDone: "USB-кабель готов. Подключите телефон.", setUsbTerms: "Условия Google",
    setStartTitle: "Запуск", setStart: "Запускать вместе с Windows", setStartText: "Kopche запускается сам, когда вы входите в Windows. То же, что галочка в меню в трее.", setStartNA: "Эта копия Kopche не может это изменить (тестовый запуск).",
    setPort: "Порт для пультов", setPortIntro: "Число, к которому подключаются телефоны. Меняйте, только если оно нужно другой программе (у Kopche это 48200).", setPortWarn: "После смены перезапустите Kopche. Связанные раньше телефоны помнят старое число: свяжите их заново (трей → Связать телефон…).", setPortReset: "Вернуть по умолчанию", setPortConfirm: "Сменить порт на {0}?\n\nСвязанные раньше телефоны нужно будет связать заново после перезапуска.", setPortSaved: "Порт сохранён. Перезапустите Kopche, чтобы он заработал.",
    impTitle: "Импорт", impReplace: "Заменить всё", impReplaceText: "Ваши кнопки и настройки заменяются (сначала сохраняются как точка восстановления, так что это можно отменить).", impAdd: "Добавить к моим", impAddText: "Отметьте, какие вкладки и кнопки взять. Ваши не меняются. Вкладка с уже знакомым именем придёт как «Имя (2)».", impAddGo: "Добавить отмеченные", impFolder: "папка, кнопок: {0}", impNone: "Отметьте хотя бы одну вкладку.", impAdded: "Добавлено: вкладок {0}, кнопок {1}.", impCancel: "Отмена",
    set: "Настройки", setRisky: "Опасные действия", setRiskyIntro: "Сначала они выключены. Включайте только то, что нужно. Срабатывает сразу, телефоны обновятся сами.", setAllow: "Разрешить «{0}»?\n\n{1}", setOn: "Включено: {0}", setOff: "Выключено: {0}", setLang: "Язык", setLangNames: { auto: "Автоматически (как в Windows)", en: "English", bg: "Български", ru: "Русский" }, setLangNote: "Перезапустите Kopche, чтобы сменить язык.", setRestartTitle: "Перезапустить Kopche", setRestartIntro: "Изменили settings.json вручную (Notepad, Notepad++)? Перезапустите Kopche, чтобы применить. Телефоны подключатся сами.", setRestart: "Перезапустить Kopche", setRestarting: "Kopche перезапускается…", setRestarted: "Kopche перезапущен",
    obsSlots: "Какая сцена для чего", obsKeys: "Кнопки сцен", obsKeysNote: "Отметьте сцену, чтобы её кнопка встала на первое свободное место открытой вкладки ({0}). Снимите отметку, чтобы убрать её. Перемещается как любая кнопка.", obsGone: "Кнопки сцен, которых больше нет в OBS", remove: "Убрать",
    obsApp: "Звук программ для стрима", obsAppIntro: "Отдельный источник OBS для каждой программы (Discord, Spotify, браузер…), чтобы кнопка «Выключить звук в стриме» убирала одну программу из стрима, а вы её по-прежнему слышали. Программе не обязательно быть запущенной.", obsAppCreate: "Создать аудиоисточники в OBS…", obsAppRunning: "Запущены сейчас", obsAppReady: "Часто используемые", obsAppOther: "Другая программа", obsAppOwn: "напр. Telegram.exe", obsAppBrowse: "Выбрать .exe…", obsAppAdd: "Добавить", obsAppHas: "есть источник", obsAppGo: "Создать источники", obsAppConfirm: "Я добавлю эти источники в OBS (в каждую сцену):\n{0}\n\nи выключу звук Desktop Audio (не удаляя его), чтобы ничего не звучало дважды.\n\nХорошо?", obsAppDone: "Добавлено: {0}. Desktop Audio выключен.", obsAppUndo: "Отменить", obsAppUndone: "Возвращено. Desktop Audio как раньше.", obsAppNone: "Отметьте хотя бы одну программу.", obsAppHave: "Программы со своим источником:", obsAppClosed: "Сначала откройте OBS.",
    obsSrc: "Источники (лично, не для стрима)", obsSrcIntro: "Какой источник в OBS — ваш микрофон, игра, Discord, камера… Их используют кнопки Личный разговор, Рабочий звонок и Удерживать для тишины и плитка Что слышит стрим. Меняется только OBS: вы и друзья по-прежнему слышите друг друга.", obsSrcMissing: "В OBS больше нет источника «{0}»",
  },
}[LANG];

const COLORS = ["neutral", "red", "green", "amber", "blue", "purple"];
const SECRET = location.hash.slice(1);
const $ = (id) => document.getElementById(id);
const el = (tag, props = {}, ...kids) => {
  const e = document.createElement(tag);
  for (const [k, v] of Object.entries(props)) {
    if (k === "class") e.className = v;
    else if (k === "text") e.textContent = v;
    else if (k.startsWith("on")) e.addEventListener(k.slice(2), v);
    else if (v !== undefined && v !== null && v !== false) e.setAttribute(k, v === true ? "" : v);
  }
  for (const kid of kids) if (kid != null) e.append(kid);
  return e;
};
const sym = (name) => el("span", { class: "sym", text: name });

// ---------- talking to the PC ----------

class Expired extends Error {}
let offline = false;

async function api(path, init = {}) {
  const r = await fetch(path, { ...init, headers: { "X-Kopche-Editor": SECRET, "Content-Type": "application/json" } });
  if (r.status === 401) throw new Expired();
  if (!r.ok) throw new Error(`HTTP ${r.status}`);
  return r.json();
}

let reqNo = 0;
async function editor(op, fields = {}) {
  const res = await api(`/edit/api/editor?locale=${LANG}`, {
    method: "POST", body: JSON.stringify({ type: "editor", v: 1, id: `pc-${++reqNo}`, op, ...fields }),
  });
  if (!res.ok) throw new Error(res.error?.message || res.error?.code || "error");
  return res.data || {};
}

// ---------- state ----------

const S = {
  rev: -1, layout: null, devices: [], grid: localStorage.getItem("kopche.grid") || "", undo: 0,
  view: JSON.parse(localStorage.getItem("kopche.view") || "null") || { profileId: null, pageId: null, folderId: null },
  selected: null, catalog: null, icons: null, form: null, copied: localStorage.getItem("kopche.copied"),
};

function saveView() { localStorage.setItem("kopche.view", JSON.stringify(S.view)); }

async function refresh(force = false) {
  try {
    const q = new URLSearchParams({ locale: LANG });
    if (S.grid) q.set("grid", S.grid);
    if (!force && S.rev >= 0) q.set("since", S.rev);
    const st = await api(`/edit/api/state?${q}`);
    setBanner(null);
    S.undo = st.undo;
    $("undo").disabled = st.undo === 0;
    if (st.layout) {
      S.rev = st.rev; S.layout = st.layout; S.devices = st.devices;
      if (!S.grid) S.grid = st.grid;
      renderGridPicker(st.grid);
      render();
    }
  } catch (e) {
    setBanner(e instanceof Expired ? TEXT.noSecret : TEXT.offline);
  }
}

function setBanner(text) {
  offline = !!text;
  $("banner").hidden = !text;
  if (text) $("banner").textContent = text;
}

let toastTimer;
function toast(text, bad = false) {
  const t = $("toast");
  t.textContent = text; t.className = bad ? "bad" : ""; t.hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => (t.hidden = true), bad ? 6000 : 2500);
}

// A change: send it, then ask for the new layout until it arrives (the PC reloads the file in ~0.5 s).
async function change(op, fields, okText) {
  try {
    const data = await editor(op, fields);
    if (okText) toast(okText);
    const rev = S.rev;
    for (let i = 0; i < 20 && S.rev === rev; i++) { await new Promise((r) => setTimeout(r, 150)); await refresh(); }
    return data;
  } catch (e) {
    if (e instanceof Expired) setBanner(TEXT.noSecret); else toast(e.message, true);
    throw e;
  }
}

async function undo() {
  try {
    const res = await api(`/edit/api/undo?locale=${LANG}`, { method: "POST" });
    if (!res.ok) { toast(res.error?.message || "error", true); await refresh(); return; }
    toast(TEXT.undone);
    closeForm();
    const rev = S.rev;
    for (let i = 0; i < 20 && S.rev === rev; i++) { await new Promise((r) => setTimeout(r, 150)); await refresh(); }
  } catch (e) { setBanner(e instanceof Expired ? TEXT.noSecret : TEXT.offline); }
}

// ---------- the board ----------

function renderGridPicker(current) {
  const sel = $("grid");
  const opts = [];
  for (const d of S.devices) opts.push([d.grid, `${d.name} (${d.grid.replace("x", "×")})${d.online ? " · " + TEXT.online : ""}`]);
  opts.push(["5x3", TEXT.phone], ["6x4", TEXT.smallTablet], ["7x5", TEXT.bigTablet]);
  const seen = new Set();
  sel.replaceChildren();
  for (const [value, label] of opts) {
    const key = value + label;
    if (seen.has(key)) continue;
    seen.add(key);
    sel.append(el("option", { value, text: label }));
  }
  sel.value = current;
}

function currentProfile() {
  const ps = S.layout.profiles;
  let p = ps.find((x) => x.id === S.view.profileId);
  if (!p) { p = ps[0]; S.view = { profileId: p.id, pageId: p.pages[0].id, folderId: null }; }
  if (!p.pages.some((x) => x.id === S.view.pageId)) S.view.pageId = p.pages[0].id;
  if (S.view.folderId && !(p.folders || []).some((f) => f.id === S.view.folderId)) S.view.folderId = null;
  return p;
}

function container() {
  const v = S.view;
  return v.folderId ? { profileId: v.profileId, folderId: v.folderId } : { profileId: v.profileId, pageId: v.pageId };
}

function render() {
  if (!S.layout) return;
  const p = currentProfile();
  saveView();

  // Tabs: click = open, right-click = rename / move / delete, drop a key = move it there, + = new tab.
  $("profiles").replaceChildren(...S.layout.profiles.map((x, i) => {
    const b = el("button", {
      class: x.id === p.id ? "on" : "", title: TEXT.tabHelp,
      onclick: () => go({ profileId: x.id, pageId: x.pages[0].id, folderId: null }),
      oncontextmenu: (e) => { e.preventDefault(); tabMenu(e, x, i); },
    }, x.icon ? sym(x.icon) : null, x.name);
    dropInto(b, () => ({ toProfileId: x.id, toPageId: basePage(x.pages[0].id) }));
    return b;
  }), el("button", { class: "add", title: TEXT.newTab, onclick: newTab }, sym("add")),
  // M27: one chat tab; this button only shows while there is none.
  S.layout.profiles.some((x) => x.kind === "chat") ? "" : el("button", { class: "add", id: "add-chat-tab", title: TEXT.chatTabHelp, onclick: newChatTab }, sym("chat")));

  // M27: the chat tab has no keys: say what it is instead of a grid.
  if (p.kind === "chat") {
    $("pages").replaceChildren();
    $("where").replaceChildren();
    const g = $("grid-view");
    g.style.gridTemplateColumns = "";
    const channel = el("b", { id: "chat-here-channel", text: "…" });
    g.replaceChildren(el("div", { class: "chat-here", id: "chat-here" }, sym("chat"),
      el("p", {}, TEXT.chatTabHere + " ", channel),
      el("button", { type: "button", class: "primary", text: TEXT.chatSettings, onclick: openSettings })));
    setApi("settings").then((d) => { channel.textContent = d.chat?.twitch || TEXT.chatNoChannel; }, () => {});
    $("help").textContent = "";
    $("tabs-note").hidden = S.layout.profiles.length <= 3;
    $("tabs-note").textContent = TEXT.phoneTabs;
    return;
  }

  // Pages of this tab. "p1.2" = keys that did not fit on p1 (same page in the file): shown, not editable on its own.
  const pages = $("pages");
  pages.replaceChildren();
  if (!S.view.folderId) {
    const bases = basePages(p);
    p.pages.forEach((pg) => {
      const base = basePage(pg.id), n = bases.indexOf(base) + 1, extra = pg.id.includes(".") ? ` (${pg.id.split(".")[1]})` : "";
      const b = el("button", {
        class: pg.id === S.view.pageId ? "on" : "", title: TEXT.pageHelp,
        onclick: () => go({ ...S.view, pageId: pg.id }),
        oncontextmenu: (e) => { e.preventDefault(); pageMenu(e, p, base, bases); },
      }, (p.pages.find((x) => x.id === base)?.name || `${TEXT.page} ${n}`) + extra);
      dropInto(b, () => ({ toProfileId: p.id, toPageId: base }));
      pages.append(b);
    });
    pages.append(el("button", { class: "add", title: TEXT.newPage, onclick: () => newPage(p) }, sym("add"), " " + TEXT.page));
  }

  const where = $("where");
  where.replaceChildren();
  let keys;
  if (S.view.folderId) {
    const f = p.folders.find((x) => x.id === S.view.folderId);
    keys = f.keys;
    where.append(el("button", { onclick: () => go({ ...S.view, folderId: null }) }, sym("arrow_back"), " " + TEXT.back),
      el("span", { text: `${TEXT.inFolder}: ${f.name || f.id}` }));
  } else keys = p.pages.find((x) => x.id === S.view.pageId).keys;
  where.append(el("button", { class: "ghost right", onclick: newFolder }, sym("create_new_folder"), " " + TEXT.newFolder));

  const { cols, rows } = S.layout.grid;
  const g = $("grid-view");
  g.style.gridTemplateColumns = `repeat(${cols}, minmax(0, 1fr))`;
  g.style.maxWidth = `${Math.min(1100, cols * 160)}px`;
  where.style.maxWidth = g.style.maxWidth;
  const byPos = new Map(keys.map((k) => [`${k.pos.col},${k.pos.row}`, k]));
  g.replaceChildren();
  for (let r = 0; r < rows; r++)
    for (let c = 0; c < cols; c++) {
      const k = byPos.get(`${c},${r}`);
      g.append(k ? keyTile(k) : emptyCell());
    }
  $("help").textContent = TEXT.help;
  $("tabs-note").hidden = S.layout.profiles.length <= 3;
  $("tabs-note").textContent = TEXT.phoneTabs;
}

function go(view) { S.view = view; closeForm(); render(); }

function imgUrl(icon) { return `/edit/img/${icon.slice(4)}?k=${encodeURIComponent(SECRET)}`; }
function iconNode(icon) { return icon?.startsWith("img:") ? el("img", { src: imgUrl(icon), alt: "" }) : icon ? sym(icon) : null; }

function keyTile(k) {
  if (k.isBack) return el("div", { class: "cell key back", title: TEXT.back, onclick: () => go({ ...S.view, folderId: null }) }, sym("arrow_back"));
  const color = k.looks?.off?.color || "neutral";
  const tile = el("div", {
    class: `cell key c-${COLORS.includes(color) || color === "grey" ? color : "neutral"}${S.selected === k.id ? " sel" : ""}`,
    draggable: "true", "data-key": k.id, title: k.label || k.id,
    onclick: () => openForm(k.id),
    ondblclick: () => { if (k.folder) go({ ...S.view, folderId: k.folder }); },
    oncontextmenu: (e) => { e.preventDefault(); keyMenu(e, k); },
    ondragstart: (e) => { e.dataTransfer.setData("text/kopche-key", k.id); e.dataTransfer.effectAllowed = "move"; tile.classList.add("dragging"); },
    ondragend: () => tile.classList.remove("dragging"),
  }, iconNode(k.icon), k.label ? el("div", { class: "label", text: k.label }) : null);
  if (color.startsWith("#")) tile.style.background = color;
  const on = k.looks?.on?.color;
  if (on) tile.append(el("span", { class: `on-dot c-${on}`, title: TEXT.oncolor }));
  if (k.folder) tile.append(el("span", { class: "badge sym", text: "folder" }));
  dropTarget(tile, k.id, k.folder || null);
  return tile;
}

function emptyCell() {
  const cell = el("div", { class: "cell empty", title: TEXT.newKey, onclick: () => openForm(null),
    oncontextmenu: (e) => { e.preventDefault(); showMenu(e, [{ icon: "add", text: TEXT.newKey, fn: () => openForm(null) }, S.copied && { icon: "content_paste", text: TEXT.paste, fn: () => pasteKey() }]); } }, sym("add"));
  dropTarget(cell, null);
  return cell;
}

// A key dropped on another key swaps with it; dropped on a folder key it goes into that folder.
function dropTarget(node, toKeyId, intoFolder) {
  node.addEventListener("dragover", (e) => { if (e.dataTransfer.types.includes("text/kopche-key")) { e.preventDefault(); node.classList.add("drop"); } });
  node.addEventListener("dragleave", () => node.classList.remove("drop"));
  node.addEventListener("drop", (e) => {
    e.preventDefault(); node.classList.remove("drop");
    const keyId = e.dataTransfer.getData("text/kopche-key");
    if (!keyId || keyId === toKeyId) return;
    if (intoFolder) moveKey(keyId, { toProfileId: S.view.profileId, toFolderId: intoFolder });
    else change("move", { ...container(), keyId, toKeyId: toKeyId ?? undefined }, TEXT.moved).catch(() => {});
  });
}

// Tabs and page buttons take a dropped key: it goes to the end of that page.
function dropInto(node, target) {
  node.addEventListener("dragover", (e) => { if (e.dataTransfer.types.includes("text/kopche-key")) { e.preventDefault(); node.classList.add("drop"); } });
  node.addEventListener("dragleave", () => node.classList.remove("drop"));
  node.addEventListener("drop", (e) => {
    e.preventDefault(); node.classList.remove("drop");
    const keyId = e.dataTransfer.getData("text/kopche-key");
    if (keyId) moveKey(keyId, target());
  });
}

function moveKey(keyId, target) {
  return change("move", { ...container(), keyId, ...target }, TEXT.moved).catch(() => {});
}

const basePage = (id) => id.split(".")[0];
const basePages = (p) => [...new Set(p.pages.map((x) => basePage(x.id)))];

function showMenu(e, items) {
  const m = $("menu");
  m.replaceChildren(...items.filter(Boolean).map((it) => it.header
    ? el("div", { class: "menu-head", text: it.header })
    : el("button", { class: it.cls || "", id: it.id, disabled: it.disabled || false, onclick: () => { hideMenu(); it.fn(); } }, sym(it.icon), it.text)));
  m.hidden = false;
  m.style.left = `${Math.min(e.clientX, innerWidth - 230)}px`;
  m.style.top = `${Math.max(8, Math.min(e.clientY, innerHeight - m.offsetHeight - 10))}px`;
}
function hideMenu() { $("menu").hidden = true; }

function keyMenu(e, k) {
  showMenu(e, [
    { icon: "edit", text: TEXT.edit, fn: () => openForm(k.id) },
    k.folder && { icon: "folder_open", text: TEXT.open, fn: () => go({ ...S.view, folderId: k.folder }) },
    { icon: "content_copy", text: TEXT.copy, fn: () => copyKey(k.id) },
    S.copied && { icon: "content_paste", text: TEXT.paste, fn: () => pasteKey() },
    { icon: "drive_file_move", text: TEXT.moveTo, fn: () => moveMenu(e, k) },
    { icon: "delete", text: TEXT.delete, fn: () => deleteKey(k.id), cls: "danger" },
  ]);
}

// "Move to…": every page and folder of every tab (a folder key only within its own tab).
function moveMenu(e, k) {
  const here = container(), items = [];
  for (const p of S.layout.profiles) {
    if (k.folder && p.id !== here.profileId) continue;
    items.push({ header: p.name });
    basePages(p).forEach((base, i) => {
      if (p.id === here.profileId && base === basePage(here.pageId || "")) return;
      const name = p.pages.find((x) => x.id === base)?.name || `${TEXT.page} ${i + 1}`;
      items.push({ icon: "description", text: name, fn: () => moveKey(k.id, { toProfileId: p.id, toPageId: base }) });
    });
    for (const f of p.folders || []) {
      if ((p.id === here.profileId && f.id === here.folderId) || f.id === k.folder) continue;
      items.push({ icon: "folder", text: f.name || f.id, fn: () => moveKey(k.id, { toProfileId: p.id, toFolderId: f.id }) });
    }
  }
  setTimeout(() => showMenu(e, items), 0);
}

function tabMenu(e, p, i) {
  const n = S.layout.profiles.length;
  showMenu(e, [
    { icon: "edit", text: TEXT.renameTab, fn: () => editTab(p) },
    { icon: "ads_click", text: TEXT.tabApps, id: "tab-apps-item", fn: () => openTabApps(p) },
    { icon: "arrow_back", text: TEXT.moveLeft, disabled: i === 0, fn: () => change("profile-update", { profileId: p.id, index: i - 1 }, TEXT.moved) },
    { icon: "arrow_forward", text: TEXT.moveRight, disabled: i === n - 1, fn: () => change("profile-update", { profileId: p.id, index: i + 1 }, TEXT.moved) },
    { icon: "delete", text: TEXT.deleteTab, disabled: n === 1, cls: "danger", fn: () => {
      if (confirm(TEXT.confirmTab.replace("{0}", p.name))) change("profile-delete", { profileId: p.id }, TEXT.deleted).catch(() => {});
    } },
  ]);
}

// M34: which programs open this tab (layout autoSwitch.processes). The list is changed here and saved at once on Save,
// as one undoable change; a program that opens another tab moves here (after asking).
async function openTabApps(p) {
  let d;
  try { d = await editor("section", { source: "tabs.apps" }); } catch (e) { toast(e.message, true); return; }
  const tab = d.tabs.find((t) => t.id === p.id);
  if (!tab) return;
  const list = [...tab.apps];
  const same = (a, b) => a.replace(/\.exe$/i, "").toLowerCase() === b.replace(/\.exe$/i, "").toLowerCase();
  const otherTab = (exe) => d.tabs.find((t) => t.id !== p.id && t.apps.some((a) => same(a, exe)));
  const nameOf = (exe) => d.running.find((r) => same(r.exe, exe))?.name;
  const add = (name) => {
    name = (name || "").trim().split(/[\\/]/).pop().trim();
    if (!name) return;
    if (!/\.exe$/i.test(name)) name += ".exe";
    if (!list.some((a) => same(a, name))) list.push(name);
    draw();
  };
  const dlg = $("tab-apps");
  const own = el("input", { type: "text", id: "tab-apps-own", placeholder: TEXT.tabAppsOwn, maxlength: 100 });
  own.onkeydown = (e) => { if (e.key === "Enter") { e.preventDefault(); add(own.value); own.value = ""; } };
  const file = el("input", { type: "file", accept: ".exe", hidden: true });
  file.onchange = () => { add(file.files[0]?.name); file.value = ""; };   // only the file's name is used
  const chip = (exe) => {
    const other = otherTab(exe), nice = nameOf(exe);
    return el("div", { class: "ta-item", "data-app": exe, title: exe }, sym("apps"), el("span", { text: (nice && !same(nice, exe) ? nice + " · " : "") + exe }),
      other ? el("span", { class: "muted", text: "(" + TEXT.tabAppsOn.replace("{0}", other.name) + ")" }) : "",
      el("button", { type: "button", class: "ghost x", title: TEXT.tabAppsRemove, onclick: () => { list.splice(list.indexOf(exe), 1); draw(); } }, sym("close")));
  };
  const draw = () => {
    const running = d.running.filter((r) => !list.some((a) => same(a, r.exe)));
    $("tab-apps-body").replaceChildren(
      el("p", { class: "muted", text: TEXT.tabAppsIntro }),
      el("div", { class: "ta-list", id: "tab-apps-list" }, ...(list.length ? list.map(chip) : [el("span", { class: "muted", text: TEXT.tabAppsNone })])),
      running.length ? el("div", { class: "app-group", text: TEXT.tabAppsRunning }) : "",
      el("div", { class: "app-list" }, ...running.map((r) => {
        const other = otherTab(r.exe);
        return el("button", { type: "button", class: "ghost run", "data-app": r.exe, title: r.exe, onclick: () => add(r.exe) },
          sym("add"), " " + r.name + (other ? " (" + TEXT.tabAppsOn.replace("{0}", other.name) + ")" : ""));
      })),
      el("div", { class: "app-own" }, own,
        el("button", { type: "button", class: "ghost", onclick: () => { add(own.value); own.value = ""; } }, TEXT.obsAppAdd),
        el("button", { type: "button", class: "ghost", onclick: () => file.click() }, sym("folder_open"), " " + TEXT.obsAppBrowse), file));
  };
  $("tab-apps-title").textContent = TEXT.tabAppsTitle.replace("{0}", tab.name);
  draw();
  $("tab-apps-save").onclick = async () => {
    if (own.value.trim()) { add(own.value); own.value = ""; }
    const moving = list.map((a) => [a, otherTab(a)]).filter(([, t]) => t);
    if (moving.length && !confirm(TEXT.tabAppsMove.replace("{0}", moving.map(([a, t]) => "• " + a + " → " + t.name).join("\n")).replace("{1}", tab.name))) return;
    try {
      await editorChange("section-change", { source: "tabs.apps", change: { action: "set", profileId: p.id, apps: list } }, TEXT.saved);
      dlg.close();
    } catch (e) { toast(e.message, true); }
  };
  $("tab-apps-cancel").onclick = () => dlg.close();
  dlg.showModal();
}

function pageMenu(e, p, base, bases) {
  const i = bases.indexOf(base), page = p.pages.find((x) => x.id === base);
  showMenu(e, [
    { icon: "edit", text: TEXT.renamePage, fn: async () => {
      const r = await askName({ title: TEXT.renamePage, name: page?.name || "", optional: true });
      if (r) change("page-update", { profileId: p.id, pageId: base, name: r.name }, TEXT.saved).catch(() => {});
    } },
    { icon: "arrow_back", text: TEXT.moveLeft, disabled: i === 0, fn: () => change("page-update", { profileId: p.id, pageId: base, index: i - 1 }, TEXT.moved) },
    { icon: "arrow_forward", text: TEXT.moveRight, disabled: i === bases.length - 1, fn: () => change("page-update", { profileId: p.id, pageId: base, index: i + 1 }, TEXT.moved) },
    { icon: "delete", text: TEXT.deletePage, disabled: bases.length === 1, cls: "danger", fn: () => {
      if (confirm(TEXT.confirmPage)) change("page-delete", { profileId: p.id, pageId: base }, TEXT.deleted).then(() => go({ ...S.view, pageId: bases[0] === base ? bases[1] : bases[0] })).catch(() => {});
    } },
  ]);
}

async function newTab() {
  const r = await askName({ title: TEXT.newTab, withIcon: true });
  if (!r) return;
  const d = await change("profile-add", { name: r.name, icon: r.icon || undefined }, TEXT.saved).catch(() => null);
  if (d?.profileId) go({ profileId: d.profileId, pageId: "p1", folderId: null });
}

// M27: the chat tab (named "Chat" in every language by the PC).
async function newChatTab() {
  const d = await change("profile-add", { name: "", kind: "chat" }, TEXT.saved).catch(() => null);
  if (d?.profileId) go({ profileId: d.profileId, pageId: "p1", folderId: null });
}

async function editTab(p) {
  const r = await askName({ title: TEXT.renameTab, name: p.name, icon: p.icon || "", withIcon: true });
  if (r) change("profile-update", { profileId: p.id, name: r.name, icon: r.icon }, TEXT.saved).catch(() => {});
}

async function newPage(p) {
  const r = await askName({ title: TEXT.newPage, optional: true });
  if (!r) return;
  const d = await change("page-add", { profileId: p.id, name: r.name || undefined }, TEXT.saved).catch(() => null);
  if (d?.pageId) go({ ...S.view, pageId: d.pageId, folderId: null });
}

async function newFolder() {
  const r = await askName({ title: TEXT.newFolder, icon: "folder", withIcon: true });
  if (r) change("folder-add", { ...container(), name: r.name, icon: r.icon || undefined }, TEXT.saved).catch(() => {});
}

// A small window asking for a name (and an icon). Resolves to { name, icon } or null (cancelled).
function askName({ title, name = "", icon = "", withIcon = false, optional = false }) {
  return new Promise((resolve) => {
    const d = $("ask");
    $("ask-title").textContent = title;
    const input = $("ask-name"), search = $("ask-icon-search"), grid = $("ask-icons"), preview = $("ask-icon-preview");
    input.value = name; input.required = !optional; input.placeholder = optional ? TEXT.optional : "";
    $("ask-icon-row").hidden = !withIcon;
    let chosen = icon;
    const draw = async () => {
      preview.replaceChildren(iconNode(chosen) || el("span", { class: "muted", text: "—" }));
      const q = search.value.trim().toLowerCase().replace(/\s+/g, "_");
      const icons = await loadIcons();
      const pick = q ? icons.filter((n) => n.includes(q)).slice(0, 48)
        : ["folder", "work", "sports_esports", "videocam", "music_note", "home", "star", "build", "apps", "mic", "chat", "bolt", "favorite", "coffee", "school", "movie"];
      grid.replaceChildren(...pick.map((n) => el("button", { type: "button", class: n === chosen ? "on" : "", title: n, onclick: () => { chosen = n; draw(); } }, sym(n))));
    };
    search.value = ""; search.oninput = draw;
    if (withIcon) draw();
    d.onclose = () => resolve(d.returnValue === "ok" ? { name: input.value.trim(), icon: chosen } : null);
    $("ask-form").onsubmit = (e) => { e.preventDefault(); if (!optional && !input.value.trim()) return; d.close("ok"); };
    $("ask-cancel").onclick = () => d.close("cancel");
    d.returnValue = "";
    d.showModal();
    input.focus(); input.select();
  });
}

// Copy and paste (M13): the copy is a new key of its own at the end of the open page or folder (first free square).
function copyKey(keyId) {
  S.copied = keyId;
  localStorage.setItem("kopche.copied", keyId);
  toast(TEXT.copied);
}

async function pasteKey() {
  if (!S.copied) return;
  const d = await change("paste", { ...container(), keyId: S.copied }, TEXT.pasted).catch(() => null);
  if (d?.keyId) { S.selected = d.keyId; render(); }
}

async function deleteKey(keyId) {
  if (S.selected === keyId) closeForm();
  await change("delete", { ...container(), keyId }, TEXT.deleted).catch(() => {});
}

// ---------- the form ----------

async function loadCatalog() {
  if (!S.catalog) S.catalog = (await editor("catalog")).actions;
  return S.catalog;
}

async function loadIcons() {
  if (!S.icons) S.icons = (await (await fetch("/edit/symbols.txt")).text()).split(/\r?\n/).filter(Boolean);
  return S.icons;
}

async function openForm(keyId) {
  hideMenu();
  closeObs(); closeBackups(); closeSettings();
  S.selected = keyId;
  render();
  const f = { keyId, kind: "simple", label: "", shortLabel: "", icon: "", color: "neutral", onColor: "red", stateful: false, action: null, detail: null, steps: null, stepsMode: false, stepSel: null, container: container() };
  S.form = f;
  try {
    await loadCatalog();
    if (keyId) {
      const d = await editor("key", { keyId });
      if (S.form !== f) return;
      Object.assign(f, {
        detail: d, kind: d.kind, label: d.label || "", shortLabel: d.shortLabel || "", icon: d.icon || "", color: d.color || "neutral",
        onColor: d.onColor || "red", stateful: !!d.stateful, action: d.action ? structuredClone(d.action) : null,
        steps: d.steps ? structuredClone(d.steps) : null, stepsMode: !!d.steps && d.kind !== "simple",
      });
      // A ready-made key with one plain action (Next, Lock…) looks like any one-action key; saved as its step list.
      if (d.steps?.length === 1 && d.kind !== "simple" && S.catalog.some((a) => a.id === d.steps[0].do))
        Object.assign(f, { kind: "simple", action: structuredClone(d.steps[0]), stepsMode: false, viaSteps: true });
    }
  } catch (e) {
    if (e instanceof Expired) setBanner(TEXT.noSecret); else toast(e.message, true);
    return;
  }
  fillForm();
}

function closeForm() {
  S.form = null;
  if (S.selected) { S.selected = null; render(); }
  $("panel").hidden = true;
}

function fillForm() {
  const f = S.form;
  $("panel").hidden = false;
  $("form-title").textContent = f.keyId ? TEXT.editKey : TEXT.newKey;
  const note = $("form-note");
  note.hidden = f.kind === "simple";
  note.textContent = f.stepsMode ? TEXT.stepsNote : TEXT.kinds[f.kind] || "";
  const readOnly = f.kind === "generated";
  for (const id of ["f-label", "f-short", "f-icon-search", "save"]) $(id).disabled = readOnly;
  $("f-label").value = f.label;
  $("f-short").value = f.shortLabel;
  $("f-icon-search").value = "";
  $("delete").hidden = !f.keyId;
  $("form-error").hidden = true;
  $("action-field").hidden = f.kind !== "simple" || f.stepsMode;
  $("steps-field").hidden = !f.stepsMode;
  // A one-action key (or a new one) can grow more steps; not an OBS action key that stands for a recipe (no steps offered).
  $("f-more-steps").hidden = f.kind !== "simple" || (!!f.keyId && !f.steps);
  if (f.stepsMode) drawSteps();
  drawIcon();
  drawIconChoices();
  drawChips();
  drawActions();
  drawParams();
  if (!readOnly) setTimeout(() => $("f-label").focus(), 0);
}

function drawIcon() {
  const p = $("f-icon-preview");
  p.replaceChildren(iconNode(S.form.icon) || el("span", { class: "muted", text: "—" }));
}

async function drawIconChoices() {
  const q = $("f-icon-search").value.trim().toLowerCase().replace(/\s+/g, "_");
  const box = $("f-icons");
  box.replaceChildren();
  const icons = await loadIcons();
  const pick = q ? icons.filter((n) => n.includes(q)).sort((a, b) => (a.startsWith(q) ? 0 : 1) - (b.startsWith(q) ? 0 : 1)).slice(0, 96)
    : ["mic", "mic_off", "volume_up", "volume_off", "headphones", "play_arrow", "pause", "skip_next", "skip_previous", "music_note",
      "videocam", "radio_button_checked", "live_tv", "coffee", "lock", "power_settings_new", "lightbulb", "language", "folder", "apps",
      "work", "sports_esports", "chat", "mail", "terminal", "content_copy", "screenshot_monitor", "bolt", "star", "favorite"];
  for (const n of pick)
    box.append(el("button", { type: "button", class: n === S.form?.icon ? "on" : "", title: n,
      onclick: () => { S.form.icon = n; drawIcon(); drawIconChoices(); } }, sym(n)));
}

function drawChips() {
  const f = S.form;
  const action = actionInfo();
  const stateful = action ? action.stateful : f.stateful;
  $("on-color-field").hidden = !stateful;
  const chips = (box, value, set) => {
    $(box).replaceChildren(...COLORS.map((c) => el("button", {
      type: "button", class: `chip c-${c}${value === c ? " on" : ""}`, title: TEXT.colors[c], "aria-label": TEXT.colors[c],
      onclick: () => { set(c); drawChips(); },
    })));
  };
  chips("f-color", f.color, (c) => (f.color = c));
  chips("f-oncolor", f.onColor, (c) => (f.onColor = c));
}

function actionInfo() { return S.form?.action ? S.catalog.find((a) => a.id === S.form.action.do) : null; }

function drawActions() {
  const sel = $("f-action");
  const q = $("f-action-search").value.trim().toLowerCase();
  sel.replaceChildren(el("option", { value: "", text: TEXT.nothing }));
  const groups = new Map();
  for (const a of S.catalog) {
    if (q && !`${a.name} ${a.description || ""} ${a.categoryName} ${a.id}`.toLowerCase().includes(q) && a.id !== S.form.action?.do) continue;
    if (!groups.has(a.categoryName)) groups.set(a.categoryName, el("optgroup", { label: a.categoryName }));
    groups.get(a.categoryName).append(el("option", { value: a.id, class: a.enabled ? "" : "off",
      text: a.enabled ? a.name : `${a.name} (${TEXT.turnedOff})` }));
  }
  sel.append(...groups.values());
  sel.value = S.form.action?.do || "";
  const a = actionInfo();
  $("f-action-desc").textContent = a?.description || "";
}

async function drawParams() {
  $("f-params").replaceChildren();
  const a = actionInfo();
  if (a) drawParamsInto($("f-params"), S.form.action, a);
}

// The settings of one step (the key's action, or one of its steps) from the action's manifest.
function drawParamsInto(box, step, a) {
  for (const p of a.params) {
    const value = step[p.name] ?? p.default;
    const title = p.title + (p.required ? " *" : "");
    if (p.kind === "boolean") {
      const input = el("input", { type: "checkbox", onchange: () => (step[p.name] = input.checked) });
      input.checked = value === true;
      box.append(el("label", { class: "field check" }, input, el("span", { text: title })));
      continue;
    }
    let input;
    if (p.kind === "choice") {
      input = el("select", { onchange: () => (step[p.name] = p.choices[input.selectedIndex - 1]?.value) },
        el("option", { value: "", text: TEXT.choose }), ...p.choices.map((c, i) => el("option", { value: String(i), text: c.label })));
      const idx = p.choices.findIndex((c) => c.value === value);
      input.value = idx >= 0 ? String(idx) : "";
    } else {
      const listId = p.optionsFrom ? `opts-${p.name}` : null;
      input = el("input", {
        type: p.kind === "integer" ? "number" : "text", min: p.min, max: p.max, placeholder: p.hint || "", list: listId,
        oninput: () => (step[p.name] = p.kind === "integer" ? (input.value === "" ? undefined : Number(input.value)) : input.value),
      });
      input.value = value ?? "";
      if (listId && p.search) {
        // Searched on the PC as you type (Twitch categories): the list is asked again a moment after typing stops.
        const dl = el("datalist", { id: listId });
        box.append(dl);
        let timer = null, asked = 0;
        const fill = (q) => {
          const n = ++asked;
          editor("options", { source: p.optionsFrom, query: q || undefined }).then((d) => {
            if (n === asked) dl.replaceChildren(...d.options.map((o) => el("option", { value: o.value })));
          }).catch(() => {});
        };
        fill("");
        input.addEventListener("input", () => { clearTimeout(timer); timer = setTimeout(() => fill(input.value.trim()), 350); });
      } else if (listId) {
        // The list shows names ("Calculator"); the key keeps the value behind a name (a path or an app id).
        // Typed text that is not a name in the list is kept as it is.
        const dl = el("datalist", { id: listId });
        box.append(dl);
        editor("options", { source: p.optionsFrom }).then((d) => {
          const byLabel = new Map(), byValue = new Map();
          for (const o of d.options) {
            const label = o.label || o.value;
            if (!byLabel.has(label)) byLabel.set(label, o.value);
            byValue.set(o.value, label);
          }
          dl.replaceChildren(...[...byLabel.keys()].map((label) => el("option", { value: label })));
          if (!input.isConnected) return;
          if (byValue.has(input.value)) input.value = byValue.get(input.value);
          else {
            // Older keys keep a shortcut path (…\File Explorer.lnk): show its name; the saved value stays as it is.
            const base = input.value.split(/[\\/]/).pop().replace(/\.(lnk|exe)$/i, "");
            if (base && byLabel.has(base)) input.value = base;
          }
          input.oninput = () => { step[p.name] = byLabel.get(input.value) ?? input.value; };
        }).catch(() => {});
      }
    }
    const label = el("label", { class: "field" }, el("span", { text: title }), input);
    if (p.format === "hotkey") {
      // Games (e.g. Fortnite) switch full screen on F11 even with Ctrl/Shift held: say so under a keys box.
      const note = el("small", { class: "warn", text: TEXT.f11Note, "data-test": `f11-${p.name}` });
      const show = () => { note.hidden = !usesF11(input.value); };
      input.addEventListener("input", show);
      show();
      label.append(note);
    }
    box.append(label);
  }
}

function usesF11(keys) { return String(keys || "").split("+").some((k) => k.trim().toUpperCase() === "F11"); }

// ---------- M13: the steps of a multi-step key ----------

function stepName(s) {
  if (s.do === "wait") return `${TEXT.waitStep} ${Math.round((s.ms ?? 0) / 100) / 10} ${TEXT.sec}`;
  const a = S.catalog.find((x) => x.id === s.do);
  if (!a) return s.name ? `${s.do}: ${s.name}` : s.do;
  const detail = s.name || a.params.map((p) => s[p.name]).find((v) => typeof v === "string" && v);
  return detail ? `${a.name} — ${detail}` : a.name;
}

function drawSteps() {
  const f = S.form;
  const list = $("f-steps");
  const move = (i, d) => { const s = f.steps.splice(i, 1)[0]; f.steps.splice(i + d, 0, s); if (f.stepSel === i) f.stepSel = i + d; drawSteps(); };
  list.replaceChildren(...f.steps.map((s, i) => el("li", { class: f.stepSel === i ? "on" : "", "data-step": String(i),
    onclick: () => { f.stepSel = f.stepSel === i ? null : i; drawSteps(); } },
    el("span", { class: "n", text: `${i + 1}.` }), el("span", { class: "t", text: stepName(s), title: stepName(s) }),
    el("button", { type: "button", class: "ghost", title: TEXT.stepUp, disabled: i === 0, onclick: (e) => { e.stopPropagation(); move(i, -1); } }, sym("arrow_upward")),
    el("button", { type: "button", class: "ghost", title: TEXT.stepDown, disabled: i === f.steps.length - 1, onclick: (e) => { e.stopPropagation(); move(i, 1); } }, sym("arrow_downward")),
    el("button", { type: "button", class: "ghost danger", title: TEXT.stepRemove, onclick: (e) => {
      e.stopPropagation(); f.steps.splice(i, 1);
      if (f.stepSel === i) f.stepSel = null; else if (f.stepSel > i) f.stepSel--;
      drawSteps();
    } }, sym("close")))));

  const add = $("f-add-step");
  const groups = new Map();
  for (const a of S.catalog) {
    if (!groups.has(a.categoryName)) groups.set(a.categoryName, el("optgroup", { label: a.categoryName }));
    groups.get(a.categoryName).append(el("option", { value: a.id, text: a.enabled ? a.name : `${a.name} (${TEXT.turnedOff})` }));
  }
  add.replaceChildren(el("option", { value: "", text: TEXT.addStep }), el("option", { value: "wait", text: TEXT.waitStep }), ...groups.values());
  add.value = "";

  const box = $("f-step-edit");
  box.replaceChildren();
  const s = f.steps[f.stepSel];
  box.hidden = !s;
  if (!s) return;
  const a = S.catalog.find((x) => x.id === s.do);
  if (s.do === "wait") {
    const input = el("input", { type: "number", min: 0, max: 3600, step: 0.1, id: "f-wait-seconds",
      oninput: () => { s.ms = Math.max(0, Math.round(Number(input.value || 0) * 1000)); $("f-steps").children[f.stepSel].querySelector(".t").textContent = stepName(s); } });
    input.value = String((s.ms ?? 0) / 1000);
    box.append(el("label", { class: "field" }, el("span", { text: TEXT.seconds }), input));
  } else if (a) {
    if (a.description) box.append(el("p", { class: "muted", text: a.description }));
    drawParamsInto(box, s, a);
  } else box.append(el("p", { class: "note", text: TEXT.keptStep }));
}

function startSteps() {
  const f = S.form;
  f.stepsMode = true;
  f.steps = f.action ? [structuredClone(f.action)] : [];
  f.stepSel = null;
  $("action-field").hidden = true;
  $("steps-field").hidden = false;
  drawSteps();
  $("f-add-step").focus();
}

const cleanStep = (s) => Object.fromEntries(Object.entries(s).filter(([, v]) => v !== undefined && v !== ""));

async function save(e) {
  e?.preventDefault();
  const f = S.form;
  if (!f || f.kind === "generated") return;
  f.label = $("f-label").value;
  f.shortLabel = $("f-short").value.trim();
  const key = { label: f.label, icon: f.icon, color: f.color };
  if (f.shortLabel || (f.detail && f.detail.shortLabel)) key.shortLabel = f.shortLabel; // M33
  const a = actionInfo();
  if ((a ? a.stateful : f.stateful)) key.onColor = f.onColor;
  // Steps go only when they changed: a ready-made key then becomes the key's own (renaming it does not).
  const same = (x) => JSON.stringify(x) === JSON.stringify(f.detail?.steps);
  const had = !!(f.detail?.action || f.viaSteps);
  if (f.stepsMode) { const steps = f.steps.map(cleanStep); if (!same(steps)) key.steps = steps; }
  else if (f.kind === "simple" && f.action && f.viaSteps) { const steps = [cleanStep(f.action)]; if (!same(steps)) key.steps = steps; }
  else if (f.kind === "simple" && f.action) key.action = cleanStep(f.action);
  else if (f.kind === "simple" && f.keyId && had) key.clearAction = true; // "Nothing": a label-only key
  try {
    if (f.keyId) await editorChange("update", { keyId: f.keyId, key }, TEXT.saved);
    else await editorChange("add", { ...f.container, key }, TEXT.saved);
    closeForm();
  } catch (err) {
    if (!(err instanceof Expired)) { $("form-error").textContent = err.message; $("form-error").hidden = false; }
  }
}

// Like change(), but the error goes to the form instead of a toast.
async function editorChange(op, fields, okText) {
  const data = await editor(op, fields);
  toast(okText);
  const rev = S.rev;
  for (let i = 0; i < 20 && S.rev === rev; i++) { await new Promise((r) => setTimeout(r, 150)); await refresh(); }
  return data;
}

// Pictures: shrunk to at most 256 px (PNG) here, then stored on the PC; the key's icon becomes img:<hash>.
async function usePicture(file) {
  if (!S.form || !file || !/^image\/(png|jpeg)$/.test(file.type)) return;
  try {
    const bmp = await createImageBitmap(file);
    const scale = Math.min(1, 256 / Math.max(bmp.width, bmp.height));
    const canvas = el("canvas", { width: Math.round(bmp.width * scale), height: Math.round(bmp.height * scale) });
    canvas.getContext("2d").drawImage(bmp, 0, 0, canvas.width, canvas.height);
    const blob = await new Promise((r) => canvas.toBlob(r, "image/png"));
    const b64 = await new Promise((r) => { const fr = new FileReader(); fr.onload = () => r(String(fr.result).split(",")[1]); fr.readAsDataURL(blob); });
    const d = await editor("image", { data: b64 });
    S.form.icon = d.icon;
    drawIcon(); drawIconChoices();
  } catch (e) { toast(e.message, true); }
}

// ---------- OBS scenes (M12): which OBS scene does each job (a plugin settings section) ----------

async function openObs() {
  closeForm(); closeBackups(); closeSettings();
  $("obs-panel").hidden = false;
  await drawObs();
}

function closeObs() { $("obs-panel").hidden = true; }

async function drawObs() {
  let d;
  try { d = await editor("section", { source: "obs.scenes" }); } catch (e) { toast(e.message, true); return; }
  $("obs-note").textContent = TEXT.obsClosed;
  $("obs-note").hidden = d.connected;
  $("obs-dot").hidden = !d.needsSetup;
  // M12b: a tick per OBS scene = its key on the deck (a normal key in the next free square of the open tab).
  const tab = currentProfile();
  $("obs-keys-note").textContent = TEXT.obsKeysNote.replace("{0}", tab.name);
  $("obs-keys").replaceChildren(...d.scenes.map((name) => {
    const on = (d.keys?.[name] || []).length > 0;
    const box = el("input", { type: "checkbox", "data-scene": name });
    box.checked = on;
    box.onchange = () => obsChange(box.checked
      ? { action: "key-on", scene: name, profileId: tab.id, pageId: S.view.pageId }
      : { action: "key-off", scene: name }, true);
    return el("label", { class: "scene-tick" }, box, el("span", { text: name }));
  }));
  $("obs-gone").replaceChildren(...(d.missing?.length ? [el("h3", { text: TEXT.obsGone })] : []),
    ...(d.missing || []).map((m) => el("div", { class: "gone" }, el("span", { text: m.scene }),
      el("button", { type: "button", class: "ghost", "data-remove": m.keyId, onclick: () => obsChange({ action: "remove-key", keyId: m.keyId }, true) }, TEXT.remove))));
  drawObsSources();
  drawObsApps();
  $("obs-slots").replaceChildren(...d.slots.map((s) => {
    // OBS's scenes; a chosen scene OBS doesn't have (now) stays in the list so the choice is visible.
    const names = [...d.scenes];
    if (s.scene && !names.includes(s.scene)) names.push(s.scene);
    const sel = el("select", { "data-slot": s.id, onchange: () => obsChange({ action: "set", slot: s.id, scene: sel.value || null }) },
      el("option", { value: "", text: TEXT.obsNone }), ...names.map((n) => el("option", { value: n, text: n })));
    sel.value = s.scene || "";
    sel.disabled = names.length === 0;
    const own = s.builtIn ? [] : [
      el("button", { type: "button", class: "ghost", title: TEXT.obsRename, onclick: async () => {
        const r = await askName({ title: TEXT.obsRename, name: s.name });
        if (r?.name) obsChange({ action: "rename", slot: s.id, name: r.name });
      } }, sym("edit")),
      el("button", { type: "button", class: "ghost", title: TEXT.delete, onclick: () => {
        if (confirm(TEXT.obsConfirmDelete.replace("{0}", s.name))) obsChange({ action: "delete", slot: s.id });
      } }, sym("delete")),
    ];
    return el("div", { class: "slot" },
      el("div", { class: "slot-head" }, el("b", { text: s.name }), ...own),
      sel,
      s.found ? null : el("p", { class: "error", text: TEXT.obsMissing.replace("{0}", s.scene) }));
  }));
}

// M16 source slots: one drop-down of OBS's sources per job (mic, desktop audio, game, Discord, music, camera, overlay).
async function drawObsSources() {
  let d;
  try { d = await editor("section", { source: "obs.sources" }); } catch (e) { $("obs-src").replaceChildren(); return; }
  $("obs-src").replaceChildren(...d.slots.map((s) => {
    const names = d.sources.map((x) => x.name);
    if (s.source && !names.includes(s.source)) names.push(s.source);
    const sel = el("select", { "data-source-slot": s.id, onchange: async () => {
      try { await editor("section-change", { source: "obs.sources", change: { action: "set", slot: s.id, source: sel.value || null } }); toast(TEXT.saved); }
      catch (e) { toast(e.message, true); }
      await drawObsSources();
    } }, el("option", { value: "", text: TEXT.obsNone }), ...names.map((n) => el("option", { value: n, text: n })));
    sel.value = s.source || "";
    sel.disabled = names.length === 0;
    return el("div", { class: "slot" },
      el("div", { class: "slot-head" }, sym(s.icon), el("b", { text: s.name })),
      sel,
      s.found ? null : el("p", { class: "error", text: TEXT.obsSrcMissing.replace("{0}", s.source) }));
  }));
}

// M23: "Create OBS audio sources for me": one Application Audio Capture per program (matched by its .exe).
const appPicked = new Set();
async function drawObsApps(open = false) {
  let d;
  try { d = await editor("section", { source: "obs.appaudio" }); } catch (e) { $("obs-app").replaceChildren(); return; }
  const box = $("obs-app");
  const have = d.apps.filter((a) => a.source);
  const parts = [];
  if (have.length) parts.push(el("div", { class: "app-have" }, sym("check_circle"),
    el("span", { text: TEXT.obsAppHave + " " + have.map((a) => a.name).join(", ") })));
  if (d.undo) parts.push(el("div", { class: "set-buttons" }, el("button", { type: "button", id: "obs-app-undo", class: "ghost", onclick: async () => {
    try { await editor("section-change", { source: "obs.appaudio", change: { action: "undo" } }); toast(TEXT.obsAppUndone); }
    catch (e) { toast(e.message, true); }
    drawObsSources(); drawObsApps();
  } }, sym("undo"), " " + TEXT.obsAppUndo + " (" + d.undo.sources.join(", ") + ")")));
  if (!open) {
    parts.push(el("div", { class: "set-buttons" }, el("button", { type: "button", id: "obs-app-open", class: "primary", disabled: !d.connected,
      onclick: () => { appPicked.clear(); drawObsApps(true); } }, sym("graphic_eq"), " " + TEXT.obsAppCreate)));
    if (!d.connected) parts.push(el("p", { class: "muted", text: TEXT.obsAppClosed }));
    box.replaceChildren(...parts);
    return;
  }
  const tick = (a) => {
    const b = el("input", { type: "checkbox", "data-app": a.exe });
    b.checked = !!a.source || appPicked.has(a.exe.toLowerCase());
    b.disabled = !!a.source;
    b.onchange = () => { if (b.checked) appPicked.add(a.exe.toLowerCase()); else appPicked.delete(a.exe.toLowerCase()); };
    return el("label", { class: a.source ? "has" : "", title: a.exe }, b, sym(a.icon || "apps"), el("span", { text: a.name + (a.source ? " · " + TEXT.obsAppHas : "") }));
  };
  const own = el("input", { type: "text", id: "obs-app-own", placeholder: TEXT.obsAppOwn });
  const file = el("input", { type: "file", accept: ".exe", hidden: true });
  const addOwn = (name) => {
    name = (name || "").trim().split(/[\\/]/).pop();
    if (!name) return;
    if (!/\.exe$/i.test(name)) name += ".exe";
    if (!d.apps.some((a) => a.exe.toLowerCase() === name.toLowerCase())) d.apps.push({ exe: name, name: name.replace(/\.exe$/i, ""), icon: "apps", own: true });
    appPicked.add(name.toLowerCase());
    draw();
  };
  file.onchange = () => addOwn(file.files[0]?.name);   // only the file's name is used: the program needn't run
  const draw = () => box.replaceChildren(...parts,
    el("div", { class: "app-group", text: TEXT.obsAppRunning }), el("div", { class: "app-list" }, ...d.apps.filter((a) => a.running).map(tick)),
    el("div", { class: "app-group", text: TEXT.obsAppReady }), el("div", { class: "app-list" }, ...d.apps.filter((a) => !a.running && a.ready).map(tick)),
    el("div", { class: "app-group", text: TEXT.obsAppOther }), el("div", { class: "app-list" }, ...d.apps.filter((a) => !a.running && !a.ready).map(tick)),
    el("div", { class: "app-own" }, own,
      el("button", { type: "button", class: "ghost", onclick: () => { addOwn(own.value); } }, TEXT.obsAppAdd),
      el("button", { type: "button", class: "ghost", onclick: () => file.click() }, sym("folder_open"), " " + TEXT.obsAppBrowse), file),
    el("div", { class: "set-buttons" },
      el("button", { type: "button", id: "obs-app-go", class: "primary", onclick: async () => {
        const pick = d.apps.filter((a) => !a.source && appPicked.has(a.exe.toLowerCase()));
        if (!pick.length) { toast(TEXT.obsAppNone, true); return; }
        if (!confirm(TEXT.obsAppConfirm.replace("{0}", pick.map((a) => "• " + a.name + " (" + a.exe + ")").join("\n")))) return;
        try {
          const r = await editor("section-change", { source: "obs.appaudio", change: { action: "create", apps: pick.map((a) => a.exe), muteDesktop: true } });
          toast(TEXT.obsAppDone.replace("{0}", (r?.created || []).join(", ")));
        } catch (e) { toast(e.message, true); }
        appPicked.clear();
        drawObsSources(); drawObsApps();
      } }, TEXT.obsAppGo),
      el("button", { type: "button", class: "ghost", onclick: () => drawObsApps() }, TEXT.impCancel)));
  draw();
}

// keys = the change adds or removes keys: wait for the new layout so the board shows it (and Undo can take it back).
async function obsChange(change, keys = false) {
  try {
    if (keys) await editorChange("section-change", { source: "obs.scenes", change }, TEXT.saved);
    else { await editor("section-change", { source: "obs.scenes", change }); toast(TEXT.saved); }
  } catch (e) { toast(e.message, true); }
  await drawObs();
}

async function addSlot() {
  const r = await askName({ title: TEXT.obsNewSlot });
  if (r?.name) await obsChange({ action: "add", name: r.name });
}

// ---------- Restore points (backups) ----------

async function bkApi(path, body) {
  const r = await api(`/edit/api/backups${path}${path.includes("?") ? "&" : "?"}locale=${LANG}`, body === undefined ? {} : { method: "POST", body: JSON.stringify(body) });
  if (r.ok === false) throw new Error(r.message || r.code);
  return r;
}

async function openBackups() {
  closeForm(); closeObs(); closeSettings();
  $("bk-panel").hidden = false;
  await drawBackups();
}

function closeBackups() { $("bk-panel").hidden = true; }

function when(iso) {
  return new Date(iso).toLocaleString(LANG, { weekday: "short", day: "numeric", month: "short", hour: "2-digit", minute: "2-digit" });
}

async function drawBackups() {
  let d;
  try { d = await bkApi(""); } catch (e) { toast(e.message, true); return; }
  // M26: the OBS tick and the stream folder (this PC only)
  $("bk-obs").hidden = !d.obs;
  if (d.obs) {
    $("bk-obs-include").checked = d.obs.include;
    if (document.activeElement !== $("bk-stream")) $("bk-stream").value = d.obs.streamFolder || "";
  }
  const list = d.points || [];
  $("bk-list").replaceChildren(...(list.length ? list.map((p) => el("div", { class: "point", "data-point": p.id },
    el("div", { class: "point-head" }, el("b", { text: p.label }),
      p.fromOtherPc ? el("span", { class: "badge other", text: TEXT.bkOther + (p.pc ? " · " + p.pc : "") }) : null,
      p.kept ? el("span", { class: "badge", text: TEXT.bkKept }) : null,
      p.obs ? el("span", { class: "badge obs", text: TEXT.bkObsBadge }) : null),
    el("div", { class: "point-when", text: when(p.created) }),
    el("div", { class: "point-buttons" },
      el("button", { type: "button", class: "primary", "data-restore": p.id, onclick: () => restorePoint(p) }, TEXT.bkRestore),
      p.obs ? el("button", { type: "button", class: "ghost", "data-restore-obs": p.id, onclick: () => restoreObs(p.label, "/restore-obs", { id: p.id }) }, TEXT.bkObsRestore) : null,
      el("button", { type: "button", class: "ghost", onclick: async () => {
        const r = await askName({ title: TEXT.bkRename, name: p.named ? p.label : "", optional: true });
        if (r) { try { await bkApi("/rename", { id: p.id, name: r.name }); } catch (e) { toast(e.message, true); } drawBackups(); }
      } }, TEXT.bkRename),
      el("button", { type: "button", class: "ghost", onclick: async () => {
        if (!confirm(TEXT.bkConfirmDelete.replace("{0}", p.label))) return;
        try { await bkApi("/delete", { id: p.id }); } catch (e) { toast(e.message, true); }
        drawBackups();
      } }, TEXT.delete)))) : [el("p", { class: "muted", text: TEXT.bkEmpty })]));
}

// M26: OBS's scenes and settings from a point (or an opened file); OBS must be closed (the server says so if not).
async function restoreObs(label, path, body) {
  if (!confirm(TEXT.bkObsConfirm.replace("{0}", label))) return;
  try {
    const r = await bkApi(path, body);
    alert(TEXT.bkObsDone.replace("{0}", r.config).replace("{1}", r.files).replace("{2}", r.stream).replace("{3}", r.safetyCopy));
  } catch (e) { toast(e.message, true); }
}

async function saveObsChoice() {
  try {
    await bkApi("/obs", { include: $("bk-obs-include").checked, streamFolder: $("bk-stream").value.trim() || null });
    toast(TEXT.bkStreamSaved);
  } catch (e) { toast(e.message, true); }
  drawBackups();
}

async function restorePoint(p) {
  if (!confirm(TEXT.bkConfirmRestore.replace("{0}", p.label))) return;
  try { await bkApi("/restore", { id: p.id }); } catch (e) { toast(e.message, true); return; }
  await afterRestore();
}

// A restore or import (from here, the tray or another window): reload everything, then say so with an Undo button.
let lastRestoreSeen = null;
async function afterRestore() {
  closeForm();
  S.rev = -1;
  await refresh(true);
  await checkRestored();
  if (!$("bk-panel").hidden) drawBackups();
}

async function checkRestored() {
  let d;
  try { d = await bkApi(""); } catch { return; }
  const last = d.last;
  if (!last || last.at === lastRestoreSeen) return;
  const first = lastRestoreSeen === null && !sessionStorage.getItem("kopche.seenRestore");
  lastRestoreSeen = last.at;
  // A restore made before this page was opened is old news.
  if (first && Date.now() - new Date(last.at).getTime() > 60000) return;
  sessionStorage.setItem("kopche.seenRestore", "1");
  closeForm();
  S.rev = -1; await refresh(true);
  $("restored-text").textContent = last.kind === "import" || last.kind === "merge" ? TEXT.bkImported : TEXT.bkRestored.replace("{0}", last.what);
  $("restored").hidden = false;
  $("restored-undo").onclick = async () => {
    $("restored").hidden = true;
    try { await bkApi("/restore", { id: last.undo }); toast(TEXT.bkUndone); } catch (e) { toast(e.message, true); }
    await afterRestore();
  };
  if (!$("bk-panel").hidden) drawBackups();
}

async function savePoint() {
  try {
    await bkApi("/save", { name: $("bk-name").value.trim() || null });
    $("bk-name").value = "";
    toast(TEXT.bkSaved);
  } catch (e) { toast(e.message, true); }
  drawBackups();
}

async function exportSettings() {
  try {
    const r = await fetch(`/edit/api/backups/export?points=${$("bk-export-points").checked}`, { method: "POST", headers: { "X-Kopche-Editor": SECRET } });
    if (!r.ok) throw new Error(`HTTP ${r.status}`);
    const name = (r.headers.get("Content-Disposition") || "").match(/filename="?([^";]+)/)?.[1] || "Kopche-settings.zip";
    const a = el("a", { href: URL.createObjectURL(await r.blob()), download: name });
    document.body.append(a); a.click(); a.remove();
  } catch (e) { toast(e.message, true); }
}

async function importSettings(file) {
  if (!file) return;
  try {
    const r = await fetch(`/edit/api/backups/open?locale=${LANG}`, { method: "POST", headers: { "X-Kopche-Editor": SECRET }, body: await file.arrayBuffer() });
    const d = await r.json();
    if (d.ok === false) throw new Error(d.message || d.code);
    showImportChoice(d);
  } catch (e) { toast(e.message, true); }
}

// M21: an opened file: "Replace everything" (as before) or "Add to mine" (tick tabs and keys).
function closeImport() { $("bk-import-box").hidden = true; $("bk-import-box").replaceChildren(); }

function showImportChoice(d) {
  const box = $("bk-import-box");
  box.hidden = false;
  const replace = async () => {
    if (!confirm(TEXT.bkConfirmImport.replace("{0}", d.text))) return;
    const points = d.points > 0 ? confirm(TEXT.bkImportPoints.replace("{0}", d.points)) : false;
    try { await bkApi(`/import?token=${d.token}&points=${points}`, {}); } catch (e) { toast(e.message, true); return; }
    closeImport();
    await afterRestore();
  };
  box.replaceChildren(...[
    el("h3", { text: TEXT.impTitle }),
    el("p", { class: "imp-text", text: d.text }),
    d.obs ? el("div", { class: "imp-choice" }, el("button", { type: "button", id: "imp-obs", class: "ghost", onclick: () => restoreObs(TEXT.impTitle, `/import-obs?token=${d.token}`, {}) }, sym("videocam"), " " + TEXT.bkObsFile)) : null,
    el("div", { class: "imp-choice" },
      el("button", { type: "button", id: "imp-replace", class: "ghost", onclick: replace }, sym("swap_horiz"), " " + TEXT.impReplace),
      el("button", { type: "button", id: "imp-add", class: "primary", onclick: () => showImportTabs(d) }, sym("playlist_add"), " " + TEXT.impAdd),
      el("button", { type: "button", class: "ghost", onclick: closeImport, text: TEXT.impCancel })),
    el("p", { class: "muted", text: TEXT.impReplaceText })].filter(Boolean));
  box.scrollIntoView({ block: "nearest" });
}

function showImportTabs(d) {
  const box = $("bk-import-box");
  const tabs = d.tabs.map((t) => {
    const tabBox = el("input", { type: "checkbox", "data-imp-tab": t.id });
    tabBox.checked = true;
    const keyBoxes = t.keys.map((k) => {
      const kb = el("input", { type: "checkbox", "data-imp-key": `${t.id}/${k.id}` });
      kb.checked = true;
      kb.addEventListener("change", () => { if (kb.checked) tabBox.checked = true; });
      return el("label", {}, kb, k.icon ? sym(k.icon) : null, el("span", { text: k.label + (k.folderKeys ? ` (${TEXT.impFolder.replace("{0}", k.folderKeys)})` : "") }));
    });
    tabBox.addEventListener("change", () => keyBoxes.forEach((l) => { l.querySelector("input").checked = tabBox.checked; }));
    return el("div", { class: "imp-tab" },
      el("label", {}, tabBox, t.icon ? sym(t.icon) : null, el("span", { text: t.name })),
      el("div", { class: "imp-keys" }, ...keyBoxes));
  });
  const go = async () => {
    const pick = {};
    box.querySelectorAll("[data-imp-tab]").forEach((tb) => {
      if (!tb.checked) return;
      const id = tb.dataset.impTab;
      pick[id] = [...box.querySelectorAll("[data-imp-key]")].filter((kb) => kb.checked && kb.dataset.impKey.startsWith(id + "/")).map((kb) => kb.dataset.impKey.slice(id.length + 1));
    });
    if (!Object.keys(pick).length) { toast(TEXT.impNone, true); return; }
    let r;
    try { r = await bkApi(`/merge?token=${d.token}`, { tabs: pick }); } catch (e) { toast(e.message, true); return; }
    closeImport();
    toast(TEXT.impAdded.replace("{0}", r.tabs.length).replace("{1}", r.keys));
    await afterRestore();
  };
  box.replaceChildren(
    el("h3", { text: TEXT.impAdd }),
    el("p", { class: "muted", text: TEXT.impAddText }),
    ...tabs,
    el("div", { class: "imp-choice" },
      el("button", { type: "button", id: "imp-add-go", class: "primary", onclick: go }, TEXT.impAddGo),
      el("button", { type: "button", class: "ghost", onclick: closeImport, text: TEXT.impCancel })));
}

// The tray's Import → "Add to mine" opens this page with ?view=import&token=…
async function openTrayImport(token) {
  await openBackups();
  try { const d = await bkApi(`/pending?token=${encodeURIComponent(token)}`); showImportChoice(d); showImportTabs(d); }
  catch (e) { toast(e.message, true); }
}

// ---------- Settings: risky actions on/off, language, Restart Kopche ----------

async function setApi(path, body) {
  const r = await api(`/edit/api/${path}?locale=${LANG}`, body === undefined ? {} : { method: "POST", body: JSON.stringify(body) });
  if (r.ok === false) throw new Error(r.message || r.code);
  return r;
}

async function openSettings() {
  closeForm(); closeObs(); closeBackups();
  $("set-panel").hidden = false;
  await drawSettings();
}

function closeSettings() { $("set-panel").hidden = true; }

// Every switch shows what the PC reports (truth rule): a click asks the PC, and the answer redraws the page.
function drawSettings(d) {
  if (!d) return setApi("settings").then(drawSettings, (e) => toast(e.message, true));
  $("set-risky").replaceChildren(...d.risky.map((a) => {
    const box = el("input", { type: "checkbox", "data-risky": a.id });
    box.checked = a.on;
    box.addEventListener("click", (e) => { e.preventDefault(); setRisky(a, !a.on); });
    return el("label", { class: "risky" + (a.on ? " on" : "") },
      el("span", { class: "sym", text: a.icon || "warning" }),
      el("span", { class: "risky-text" }, el("b", { text: a.name }), el("span", { class: "muted", text: a.warning })),
      box, el("span", { class: "switch" }));
  }));
  const sel = $("set-lang");
  sel.replaceChildren(...["auto", "en", "bg", "ru"].map((l) => el("option", { value: l, text: TEXT.setLangNames[l] })));
  sel.value = d.language;
  $("set-lang-note").hidden = !d.restartNeeded;
  drawObsConnection(d.obs);
  drawChat(d.chat);
  drawTwitchApi(d.twitchApi);
  drawStartWithWindows(d.startWithWindows);
  drawUsb(d.usb);
  drawPort(d);
}

// M22: the USB cable helper (Google's adb, downloaded only when the person agrees).
function drawUsb(u) {
  $("set-usb-title").hidden = $("set-usb-intro").hidden = !u;
  if (!u) { $("set-usb").replaceChildren(); return; }
  const text = { installed: TEXT.setUsbInstalled.replace("{0}", u.path || ""), kopche: TEXT.setUsbKopche.replace("{0}", u.version || ""),
    missing: TEXT.setUsbMissing, downloading: TEXT.setUsbDownloading, off: TEXT.setUsbOff }[u.status] || u.status;
  const ready = u.status === "installed" || u.status === "kopche";
  $("set-usb").replaceChildren(
    el("p", { class: "set-status" + (ready ? " good" : ""), id: "set-usb-status" }, sym(ready ? "check_circle" : u.status === "downloading" ? "downloading" : "usb"), " " + text),
    u.status === "missing" ? el("div", { class: "set-buttons" },
      el("button", { type: "button", id: "set-usb-get", class: "primary", text: TEXT.setUsbGet, onclick: async (e) => {
        if (!confirm(TEXT.setUsbConfirm)) return;
        e.target.disabled = true;
        $("set-usb-status").replaceChildren(sym("downloading"), " " + TEXT.setUsbDownloading);
        try { drawSettings(await setApi("settings", { usb: "setup" })); toast(TEXT.setUsbDone); }
        catch (err) { toast(err.message, true); drawSettings(); }
      } }),
      el("a", { href: u.terms, target: "_blank", rel: "noopener", text: TEXT.setUsbTerms })) : "");
}

// M20: a switch row like the risky ones (icon, name, line under it).
function switchRow(icon, name, text, on, attr, onClick) {
  const box = el("input", { type: "checkbox", [attr]: "" });
  box.checked = on;
  box.addEventListener("click", (e) => { e.preventDefault(); onClick(!on); });
  return el("label", { class: "risky" + (on ? " on" : "") },
    el("span", { class: "sym", text: icon }),
    el("span", { class: "risky-text" }, el("b", { text: name }), el("span", { class: "muted", text })),
    box, el("span", { class: "switch" }));
}

// M20: OBS connection. The password is never sent to this page: it only learns whether one is saved.
function drawObsConnection(o) {
  const st = TEXT.setObsStatus[o.status] || o.status;
  const good = o.status === "connected";
  const host = el("input", { id: "set-obs-host", value: o.host, spellcheck: "false" });
  const port = el("input", { id: "set-obs-port", class: "num", type: "number", min: 1, max: 65535, value: o.port });
  const pw = el("input", { id: "set-obs-password", type: "password", autocomplete: "new-password", placeholder: o.passwordSet ? TEXT.setObsPwSaved : TEXT.setObsPwAuto });
  const save = el("button", { type: "button", id: "set-obs-save", class: "primary", text: TEXT.setSave, onclick: () =>
    saveObs({ host: host.value, port: Number(port.value), password: pw.value || undefined }) });
  const auto = o.passwordSet ? el("button", { type: "button", id: "set-obs-auto", class: "ghost", text: TEXT.setObsPwForget, onclick: () => saveObs({ passwordAuto: true }) }) : null;
  $("set-obs").replaceChildren(
    switchRow("videocam", TEXT.setObsOn, TEXT.setObsOnText, o.enabled, "data-obs-enabled", (on) => saveObs({ enabled: on })),
    el("div", { class: "set-status " + (good ? "good" : "bad"), id: "set-obs-status", "data-status": o.status }, sym(good ? "check_circle" : "info"), el("span", { text: st })),
    el("div", { class: "set-row" }, el("span", { text: TEXT.setObsHost }), host),
    el("div", { class: "set-row" }, el("span", { text: TEXT.setObsPort }), port),
    el("div", { class: "set-row" }, el("span", { text: TEXT.setObsPassword }), pw),
    el("div", { class: "set-buttons" }, save, auto));
}

async function saveObs(change) {
  try {
    const d = await setApi("settings", { obs: change });
    toast(TEXT.setObsSaved);
    drawSettings(d);
    // Connecting takes a moment: show the new status when it is known.
    setTimeout(() => { if (!$("set-panel").hidden) drawSettings(); }, 2500);
  } catch (e) { toast(e.message, true); drawSettings(); }
}

// M27: the Twitch channel the phone's chat tab shows.
function drawChat(c) {
  if (!c) return;
  const name = el("input", { id: "set-chat-twitch", value: c.twitch || "", spellcheck: "false", placeholder: "twitch.tv/…" });
  const save = async () => {
    try {
      drawSettings(await setApi("settings", { chat: { twitch: name.value } }));
      toast(TEXT.setChatSaved);
      setTimeout(() => { if (!$("set-panel").hidden) drawSettings(); }, 2500);
    } catch (e) { toast(e.message, true); }
  };
  name.addEventListener("keydown", (e) => { if (e.key === "Enter") save(); });
  const good = c.status === "live";
  $("set-chat").replaceChildren(
    el("div", { class: "set-status " + (good ? "good" : "bad"), id: "set-chat-status", "data-status": c.status }, sym(good ? "check_circle" : "info"),
      el("span", { text: TEXT.setChatStatus[c.status] || c.status })),
    el("div", { class: "set-row" }, el("span", { text: TEXT.setChatChannel }), name),
    el("div", { class: "set-buttons" }, el("button", { type: "button", id: "set-chat-save", class: "primary", text: TEXT.setSave, onclick: save })));
}

// M29: the Twitch login for the stream info keys (device code: the person types a code at twitch.tv/activate).
let twPoll = null;
function drawTwitchApi(w) {
  $("set-tw").hidden = !w; $("set-tw-title").hidden = !w; $("set-tw-intro").hidden = !w;
  clearTimeout(twPoll);
  if (!w) return;
  const send = async (o, saved) => {
    try { drawSettings(await setApi("settings", { twitchApi: o })); if (saved) toast(saved); } catch (e) { toast(e.message, true); }
  };
  const id = el("input", { id: "set-tw-client", value: w.clientId || "", spellcheck: "false", autocomplete: "off" });
  const parts = [el("div", { class: "set-row" }, el("span", { text: TEXT.setTwClient }), id,
    el("button", { type: "button", id: "set-tw-client-save", class: "ghost", text: TEXT.setSave, onclick: () => send({ clientId: id.value.trim() }, TEXT.setTwSaved) }))];
  if (w.login) {
    parts.push(el("div", { class: "set-status good", id: "set-tw-status" }, sym("check_circle"), el("span", { text: TEXT.setTwAs.replace("{0}", w.login) })));
    if (w.category || w.title) parts.push(el("p", { class: "muted", id: "set-tw-now", text: TEXT.setTwNow.replace("{0}", w.category || "—").replace("{1}", w.title || "") }));
    parts.push(el("div", { class: "set-buttons" }, el("button", { type: "button", id: "set-tw-logout", class: "ghost", text: TEXT.setTwLogout, onclick: () => send({ logout: true }) })));
  } else if (w.code) {
    parts.push(el("p", { text: TEXT.setTwCode.replace("{0}", w.uri || "twitch.tv/activate") }),
      el("div", { class: "tw-code", id: "set-tw-code", text: w.code }),
      el("div", { class: "set-buttons" }, el("button", { type: "button", class: "primary", onclick: () => window.open(w.uri || "https://www.twitch.tv/activate", "_blank", "noopener") }, sym("open_in_new"), " twitch.tv/activate")));
    // Waiting for "Authorize": look again every 3 s while the panel is open.
    twPoll = setTimeout(() => { if (!$("set-panel").hidden) drawSettings(); }, 3000);
  } else {
    if (w.error) parts.push(el("div", { class: "set-status bad", id: "set-tw-status" }, sym("info"), el("span", { text: w.error })));
    parts.push(el("div", { class: "set-buttons" }, el("button", { type: "button", id: "set-tw-login", class: "primary", text: TEXT.setTwLogin,
      onclick: () => w.clientId ? send({ login: true }) : toast(TEXT.setTwNoClient, true) })));
  }
  $("set-tw").replaceChildren(...parts);
}

// M20: the same setting as the tray tick (both read it from the PC each time).
function drawStartWithWindows(on) {
  $("set-start").replaceChildren(on === null || on === undefined
    ? el("p", { class: "muted", text: TEXT.setStartNA })
    : switchRow("power_settings_new", TEXT.setStart, TEXT.setStartText, on, "data-start-with-windows", async (want) => {
        try { drawSettings(await setApi("settings", { startWithWindows: want })); }
        catch (e) { toast(e.message, true); drawSettings(); }
      }));
}

// M20: the deck port, used from the next start.
function drawPort(d) {
  const port = el("input", { id: "set-port-number", class: "num", type: "number", min: 1024, max: 65535, value: d.port });
  const savePort = async (n) => {
    if (n === d.port) return;
    if (!confirm(TEXT.setPortConfirm.replace("{0}", n))) return;
    try { const r = await setApi("settings", { port: n }); toast(TEXT.setPortSaved); drawSettings(r); }
    catch (e) { toast(e.message, true); drawSettings(); }
  };
  $("set-port").replaceChildren(
    el("div", { class: "set-row" }, el("span", { text: TEXT.setObsPort }), port,
      el("button", { type: "button", id: "set-port-save", class: "primary", text: TEXT.setSave, onclick: () => savePort(Number(port.value)) })),
    el("div", { class: "set-buttons" },
      el("button", { type: "button", id: "set-port-reset", class: "ghost", text: TEXT.setPortReset, disabled: d.port === d.portDefault, onclick: () => savePort(d.portDefault) })),
    el("p", { class: "note set-warn", text: TEXT.setPortWarn }));
}

async function setRisky(a, on) {
  if (on && !confirm(TEXT.setAllow.replace("{0}", a.name).replace("{1}", a.warning))) return;
  try {
    drawSettings(await setApi("settings", { risky: { id: a.id, on } }));
    S.catalog = null; // the key form's action list shows the new state
    toast((on ? TEXT.setOn : TEXT.setOff).replace("{0}", a.name));
  } catch (e) { toast(e.message, true); drawSettings(); }
}

async function setLanguage() {
  try { drawSettings(await setApi("settings", { language: $("set-lang").value })); }
  catch (e) { toast(e.message, true); drawSettings(); }
}

// Restart Kopche: the new copy keeps this page's address and secret, so the page just waits for it.
async function restartKopche() {
  let before;
  try { before = (await setApi("settings")).pid; await setApi("restart", {}); }
  catch (e) { alert(e.message); return; }
  toast(TEXT.setRestarting);
  for (let i = 0; i < 60; i++) {
    await new Promise((r) => setTimeout(r, 1000));
    let d;
    try { d = await setApi("settings"); } catch { continue; }
    if (d.pid === before) continue;
    // A new language: open the page again in it (and stay on Settings).
    const want = d.languageInUse === "auto" ? null : d.languageInUse;
    if ((want || null) !== (new URLSearchParams(location.search).get("lang") || null)) {
      const q = new URLSearchParams(location.search);
      if (want) q.set("lang", want); else q.delete("lang");
      q.set("view", "settings");
      location.replace(`${location.pathname}?${q}${location.hash}`);
      return;
    }
    toast(TEXT.setRestarted);
    drawSettings(d);
    return;
  }
}

// ---------- wiring ----------

function init() {
  document.documentElement.lang = LANG;
  const t = (id, text) => ($(id).textContent = text);
  t("t-title", "— " + TEXT.title); t("t-screen", TEXT.screen); t("t-undo", TEXT.undo); t("t-name", TEXT.name); t("t-short", TEXT.shortName); t("t-short-note", TEXT.shortNote); t("t-icon", TEXT.icon);
  t("t-picture", TEXT.picture); t("f-icon-clear", TEXT.noIcon); t("t-color", TEXT.color); t("t-oncolor", TEXT.oncolor);
  t("t-does", TEXT.does); t("t-steps", TEXT.steps); t("f-more-steps", TEXT.moreSteps); t("save", TEXT.save); t("cancel", TEXT.cancel); t("delete", TEXT.delete);
  t("ask-ok", TEXT.ok); t("ask-cancel", TEXT.cancel); t("tab-apps-save", TEXT.save); t("tab-apps-cancel", TEXT.cancel); $("ask-icon-search").placeholder = TEXT.searchIcon;
  document.title = `Kopche — ${TEXT.title}`;
  $("f-icon-search").placeholder = TEXT.searchIcon;
  $("f-action-search").placeholder = TEXT.searchAction;

  if (!SECRET) { setBanner(TEXT.noSecret); return; }

  t("t-obs", TEXT.obs); t("obs-title", TEXT.obs); t("obs-slots-title", TEXT.obsSlots); t("obs-keys-title", TEXT.obsKeys); t("obs-intro", TEXT.obsIntro); t("obs-src-title", TEXT.obsSrc); t("obs-src-intro", TEXT.obsSrcIntro); t("obs-app-title", TEXT.obsApp); t("obs-app-intro", TEXT.obsAppIntro); t("t-obs-add", TEXT.obsAdd); t("obs-close", TEXT.close);
  $("obs-btn").addEventListener("click", openObs);
  t("t-bk", TEXT.bk); t("bk-title", TEXT.bk); t("bk-intro", TEXT.bkIntro); t("bk-save", TEXT.bkSave); t("t-bk-export", TEXT.bkExport);
  t("t-bk-obs", TEXT.bkObs); t("bk-obs-text", TEXT.bkObsText); t("bk-stream-save", TEXT.bkStreamSave); $("bk-stream").title = TEXT.bkStream; $("bk-stream").placeholder = TEXT.bkStream;
  t("t-bk-export-points", TEXT.bkExportPoints); t("t-bk-import", TEXT.bkImport); t("bk-list-title", TEXT.bkList); t("bk-close", TEXT.close); t("restored-undo", TEXT.bkUndo);
  $("bk-name").placeholder = TEXT.bkName;
  $("bk-btn").addEventListener("click", openBackups);
  $("bk-close").addEventListener("click", closeBackups);
  $("bk-save").addEventListener("click", savePoint);
  $("bk-obs-include").addEventListener("change", saveObsChoice);
  $("bk-stream-save").addEventListener("click", saveObsChoice);
  $("bk-name").addEventListener("keydown", (e) => { if (e.key === "Enter") savePoint(); });
  $("bk-export").addEventListener("click", exportSettings);
  $("bk-import").addEventListener("click", () => $("bk-file").click());
  $("bk-file").addEventListener("change", () => { importSettings($("bk-file").files[0]); $("bk-file").value = ""; });
  $("restored-close").addEventListener("click", () => ($("restored").hidden = true));
  t("t-set", TEXT.set); t("set-title", TEXT.set); t("set-risky-title", TEXT.setRisky); t("set-risky-intro", TEXT.setRiskyIntro);
  t("set-obs-title", TEXT.setObs); t("set-obs-intro", TEXT.setObsIntro); t("set-chat-title", TEXT.setChat); t("set-chat-intro", TEXT.setChatIntro); t("set-tw-title", TEXT.setTw); t("set-tw-intro", TEXT.setTwIntro); t("set-start-title", TEXT.setStartTitle);
  t("set-usb-title", TEXT.setUsb); t("set-usb-intro", TEXT.setUsbIntro);
  t("set-port-title", TEXT.setPort); t("set-port-intro", TEXT.setPortIntro);
  // The tray tick can change "Start with Windows" while the page is open: read it again when the page comes back.
  window.addEventListener("focus", () => { if (!$("set-panel").hidden) drawSettings(); });
  t("set-lang-title", TEXT.setLang); t("set-lang-text", TEXT.setLangNote); t("set-lang-restart", TEXT.setRestart);
  t("set-restart-title", TEXT.setRestartTitle); t("set-restart-intro", TEXT.setRestartIntro); t("t-set-restart", TEXT.setRestart); t("set-close", TEXT.close);
  $("set-btn").addEventListener("click", openSettings);
  $("set-close").addEventListener("click", closeSettings);
  $("set-lang").addEventListener("change", setLanguage);
  $("set-lang-restart").addEventListener("click", restartKopche);
  $("set-restart").addEventListener("click", restartKopche);
  // The tray's "Settings…" opens this page with ?view=settings.
  if (new URLSearchParams(location.search).get("view") === "settings") openSettings();
  if (new URLSearchParams(location.search).get("view") === "import") openTrayImport(new URLSearchParams(location.search).get("token") || "");
  checkRestored(); setInterval(checkRestored, 2000);
  // The tray's "Restore points…" opens this page with ?view=backups.
  if (new URLSearchParams(location.search).get("view") === "backups") openBackups();
  $("obs-close").addEventListener("click", closeObs);
  $("obs-add").addEventListener("click", addSlot);
  // The button shows only when the OBS plugin is there (it offers the section).
  // ...with a dot while OBS is connected and nothing is set up yet (first-time hint).
  const obsCheck = () => editor("section", { source: "obs.scenes" }).then((d) => { $("obs-btn").hidden = false; $("obs-dot").hidden = !d.needsSetup; }).catch(() => {});
  obsCheck(); setInterval(obsCheck, 10000);

  $("grid").addEventListener("change", () => { S.grid = $("grid").value; localStorage.setItem("kopche.grid", S.grid); refresh(true); });
  $("undo").addEventListener("click", undo);
  $("form").addEventListener("submit", save);
  $("cancel").addEventListener("click", closeForm);
  $("delete").addEventListener("click", () => S.form?.keyId && deleteKey(S.form.keyId));
  $("f-icon-search").addEventListener("input", drawIconChoices);
  $("f-icon-clear").addEventListener("click", () => { S.form.icon = ""; drawIcon(); drawIconChoices(); });
  $("f-picture").addEventListener("click", () => $("f-file").click());
  $("f-file").addEventListener("change", () => { usePicture($("f-file").files[0]); $("f-file").value = ""; });
  $("f-action-search").addEventListener("input", drawActions);
  $("f-more-steps").addEventListener("click", startSteps);
  $("f-add-step").addEventListener("change", () => {
    const id = $("f-add-step").value;
    if (!id) return;
    S.form.steps.push(id === "wait" ? { do: "wait", ms: 1000 } : { do: id });
    S.form.stepSel = S.form.steps.length - 1;
    drawSteps();
  });
  $("f-action").addEventListener("change", () => {
    const id = $("f-action").value;
    S.form.action = id ? { do: id } : null;
    const a = actionInfo();
    $("f-action-desc").textContent = a?.description || "";
    // Like the phone: an empty name and icon are filled from the action.
    if (a && !$("f-label").value.trim()) $("f-label").value = a.name;
    if (a?.icon && !S.form.icon) { S.form.icon = a.icon; drawIcon(); drawIconChoices(); }
    drawParams(); drawChips();
  });
  $("panel").addEventListener("dragover", (e) => { if (e.dataTransfer.types.includes("Files")) e.preventDefault(); });
  $("panel").addEventListener("drop", (e) => { if (e.dataTransfer.files.length) { e.preventDefault(); usePicture(e.dataTransfer.files[0]); } });
  document.addEventListener("paste", (e) => {
    const file = [...(e.clipboardData?.files || [])].find((f) => f.type.startsWith("image/"));
    if (file && S.form) { e.preventDefault(); usePicture(file); }
    else if (/^kopche-key:[\w-]+$/.test(e.clipboardData?.getData("text/plain") || "")) {
      e.preventDefault();
      S.copied = e.clipboardData.getData("text/plain").slice(11);
      if (S.form && !S.form.keyId) closeForm(); // Ctrl+V right after clicking an empty square
      pasteKey();
    }
  });
  // Ctrl+C with a key chosen and no text selected copies the key (a marker in the clipboard, so Ctrl+V works anywhere on the page).
  document.addEventListener("copy", (e) => {
    const f = document.activeElement;
    const textChosen = String(getSelection()) || (f && typeof f.selectionStart === "number" && f.selectionStart !== f.selectionEnd);
    if (!S.selected || textChosen) return;
    e.preventDefault();
    e.clipboardData.setData("text/plain", "kopche-key:" + S.selected);
    copyKey(S.selected);
  });
  document.addEventListener("click", (e) => { if (!$("menu").contains(e.target)) hideMenu(); });
  document.addEventListener("keydown", (e) => {
    // Shortcuts by key position (e.code) as well as by letter: Ctrl+З on a Bulgarian/Russian layout is Ctrl+Z.
    const is = (letter) => e.code === "Key" + letter.toUpperCase() || e.key.toLowerCase() === letter;
    const typing = /^(INPUT|SELECT|TEXTAREA)$/.test(document.activeElement?.tagName);
    if ((e.ctrlKey || e.metaKey) && is("z") && !typing) { e.preventDefault(); undo(); }
    else if ((e.ctrlKey || e.metaKey) && is("s") && S.form) { e.preventDefault(); save(); }
    else if (e.key === "Escape") { hideMenu(); closeForm(); closeObs(); closeBackups(); closeSettings(); }
    else if (e.key === "Delete" && !typing && S.selected) { e.preventDefault(); deleteKey(S.selected); }
  });

  refresh(true);
  setInterval(() => refresh(), 1000);
}

init();
