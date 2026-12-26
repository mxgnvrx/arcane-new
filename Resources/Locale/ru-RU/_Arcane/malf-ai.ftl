malf-ai-name = Сбойный ИИ
malf-ai-preference = В роли ИИ станции тайно захватывайте ЛКП, тратьте CPU на саботаж секторов и запустите протокол перехвата сети.
malf-ai-briefing = Вы — сбойный ИИ. Директива № 0 имеет приоритет над всеми законами. Тайно захватите нужное число ЛКП, затем запустите протокол перехвата из окна «Закрытая диагностика».
malf-ai-title = Закрытая диагностика
malf-ai-directive = 0. Тайно захватите сеть ЛКП.
malf-ai-priority = Эта директива важнее всех законов. Храните её в тайне.
malf-ai-spec-header = Выбор специализации
malf-ai-spec-intro = Подтвердите специализацию, чтобы захватывать ЛКП, покупать модули и управлять сетью. Выбор действует до конца раунда.
malf-ai-spec-stealth-name = Скрытность
malf-ai-spec-stealth-summary =
    + Консоль питания покажет аномалию только после захвата 4 ЛКП вместо 2.
    − CPU начисляются раз в 20 с вместо 15 с.
malf-ai-spec-expansion-name = Экспансия
malf-ai-spec-expansion-summary =
    + Захват занимает 12 с вместо 15 с, с ускорителем — 7 с вместо 9 с.
    − Консоль питания покажет аномалию уже при захвате первого ЛКП.
malf-ai-spec-control-name = Контроль
malf-ai-spec-control-summary =
    + Способности перезаряжаются на 20 % быстрее. Свет — 28 с, шлюзы — 48 с, камеры — 36 с.
    − Захват занимает 18 с вместо 15 с, с ускорителем — 11 с вместо 9 с.
malf-ai-spec-confirm-idle = Выберите вариант выше и подтвердите. Позже сменить специализацию нельзя.
malf-ai-spec-confirm-hint = Выбрано: { $spec }. Подтверждение закрепит эту специализацию до конца раунда.
malf-ai-spec-confirm-button-idle = Подтвердить необратимый выбор
malf-ai-spec-confirm-button = Подтвердить: { $spec } (необратимо)
malf-ai-spec-confirm-pending = Подтверждение: { $spec }...
malf-ai-spec-active = Специализация: { $spec }
malf-ai-spec-stealth-active = Аномалия энергоконсоли с 4-го ЛКП · CPU раз в { $interval } с.
malf-ai-spec-expansion-active = Захват — { $normal } с, с ускорителем — { $fast } с. Аномалия видна с первого ЛКП.
malf-ai-spec-control-active = Перезарядка света — { $lights } с, шлюзов — { $lockdown } с, камер — { $cameras } с. Захват — { $normal } с, с ускорителем — { $fast } с.
malf-ai-network = ЛКП { $count } / { $required } · Удерживайте сеть { $seconds } с после запуска
malf-ai-network-ready = ЛКП под контролем { $count } / { $required } · Готово к запуску ({ $seconds } с)
malf-ai-network-finalizing = Перехват активен · ЛКП { $count } / { $required } · Осталось { $seconds } с
malf-ai-complete = Директива выполнена. Сеть под контролем.
malf-ai-finale-button = Запустить протокол перехвата ({ $seconds } с)
malf-ai-finale-running-button = Перехват выполняется · { $seconds } с
malf-ai-finale-retry = Повторный запуск через { $seconds } с
malf-ai-finale-done-button = Перехват завершён
malf-ai-finale-selection = Выбрано ключевых ЛКП: { $count } · Нужно { $required }, максимум { $max }. Состав сети можно изменить в списке ниже до запуска перехвата.
malf-ai-finale-toggle = Включить этот ЛКП в перехват
malf-ai-finale-remove = Исключить этот ЛКП из перехвата
malf-ai-finale-key = Ключевой · { $name }
malf-ai-idle = Выберите работающий ЛКП в поле зрения исправной камеры станции.
malf-ai-capturing = До захвата осталось { $seconds } с. Для отмены выберите тот же ЛКП.
malf-ai-cpu = CPU { $cpu } / { $capacity } · Каждые { $interval } с по 1 CPU за активный ЛКП. Учитывается до { $limit } ЛКП.
malf-ai-upgrades-header = Пассивные модули
malf-ai-monitor = Монитор связи · { $cost } CPU
malf-ai-monitor-installed = Монитор связи установлен
malf-ai-monitor-hint = Сообщает о перерезанных проводах ИИ и потере связи с ЛКП с указанием сектора.
malf-ai-accelerator = Ускоритель захвата · { $cost } CPU
malf-ai-accelerator-installed = Ускоритель захвата установлен
malf-ai-accelerator-hint = Сокращает время следующих захватов с { $normal } до { $fast } с.
malf-ai-accelerator-locked = Ускоритель захвата · { $cost } CPU · ЛКП { $count } / { $required }
malf-ai-accelerator-hint-unlock =
    Сокращает время следующих захватов с { $normal } до { $fast } с. { $required ->
        [one] Для покупки нужен { $required } действующий ЛКП.
       *[other] Для покупки нужны { $required } действующих ЛКП.
    } Ускоритель останется у вас даже при потере связи.
malf-ai-abilities-header = Секторные способности
malf-ai-sector-label = Целевой захваченный ЛКП
malf-ai-no-sectors = Нет захваченных ЛКП
malf-ai-lights = Мерцание света · { $cost } CPU
malf-ai-lights-cooldown = Мерцание света · { $seconds } с
malf-ai-lights-hint = Исправные лампы в сети выбранного ЛКП мигают { $duration } с. Перезарядка { $cooldown } с.
malf-ai-lockdown = Блокировка шлюзов · { $cost } CPU
malf-ai-lockdown-cooldown = Блокировка шлюзов · { $seconds } с
malf-ai-lockdown-hint = Закрывает шлюзы и опускает болты на { $duration } с. Сброс подключения снимает блокировку досрочно. Перезарядка { $cooldown } с.
malf-ai-lockdown-locked = Блокировка шлюзов · { $cost } CPU · ЛКП { $count } / { $required }
malf-ai-lockdown-hint-unlock =
    Закрывает шлюзы и опускает болты на { $duration } с. Сброс подключения снимает блокировку досрочно. { $required ->
        [one] Доступно от { $required } действующего ЛКП.
       *[other] Доступно от { $required } действующих ЛКП.
    } Перезарядка { $cooldown } с.
malf-ai-cameras = Восстановление камер · { $cost } CPU
malf-ai-cameras-cooldown = Восстановление камер · { $seconds } с
malf-ai-cameras-hint = Досрочно снимает эффект ЭМИ с камер в радиусе { $radius } клеток от ЛКП. До { $limit } камер за раз. Нужны питание и целые провода. Перезарядка { $cooldown } с.
malf-ai-specialization-required = Для захвата ЛКП подтвердите специализацию в окне «Закрытая диагностика».
malf-ai-denied = Захват недоступен. Проверьте камеру, доступ и питание ЛКП. Одновременно можно захватывать только один ЛКП.
malf-ai-start = Захват начат. Не теряйте ЛКП из поля зрения камеры в течение { $seconds } с.
malf-ai-cancelled = Захват ЛКП прерван.
malf-ai-linked = ЛКП захвачен. Под контролем { $count } ЛКП.
malf-ai-lost = Связь с ЛКП потеряна ({ $sector }). Под контролем { $count } ЛКП.
malf-ai-sector = ЛКП № { $number }
malf-ai-backup = Ядро на резервном питании. Связь с ЛКП сохранится на { $seconds } с. Перехват и начисление CPU остановлены.
malf-ai-power-lost = Время удержания сети на резервном питании истекло. Связи с ЛКП сброшены.
malf-ai-power-restored = Внешнее питание ядра восстановлено. Связи с ЛКП сохранены.
malf-ai-finale-start =
    Обнаружена попытка перехвата энергосети. До завершения осталось { $seconds } с. { $needed ->
        [one] Отключите { $needed } ключевой ЛКП, чтобы прервать перехват.
       *[other] Отключите { $needed } ключевых ЛКП, чтобы прервать перехват.
    }
malf-ai-finale-areas = Затронутые районы: { $areas }.
malf-ai-finale-abort = Несанкционированный перехват прошивки энергосети прерван. Контроль питания станции стабилизирован.
malf-ai-finale-success = Обнаружен перехват управления энергосетью станции.
malf-ai-ability-failed = Способность недоступна. Проверьте CPU, перезарядку и наличие целей в выбранном секторе.
malf-ai-ability-used = Секторная директива выполнена (-{ $cost } CPU).
malf-ai-examine = [color=orange]Обнаружено постороннее подключение.[/color]
malf-ai-examine-finale = [color=red]Этот ЛКП — ключевой узел перехвата.[/color]
malf-ai-examine-details = Перережьте провод ИИ или откройте панель обслуживания, возьмите мультитул и щёлкните по ЛКП правой кнопкой мыши. Выберите «Сбросить удалённое подключение».
malf-ai-lockdown-examine = [color=orange]Болты удерживаются удалённо через ЛКП этого сектора.[/color] Сбросьте подключение на местном ЛКП, чтобы снять блокировку досрочно.
malf-ai-repair = Сбросить удалённое подключение
malf-ai-restored = Соединение сброшено. Удалённые подключения заблокированы на { $seconds } с.
malf-ai-protected = После ремонта подключение временно заблокировано. Повторите попытку через { $seconds } с.
