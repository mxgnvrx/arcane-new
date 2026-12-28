malf-ai-name = Сбойный ИИ
malf-ai-preference = В роли ИИ станции тайно захватывайте ЛКП, устраивайте диверсии и перехватите управление энергосетью или передайте похищенные данные.
malf-ai-briefing = Вы — сбойный ИИ. Директива № 0 важнее остальных законов. Храните её в тайне. Откройте «Закрытую диагностику», подтвердите специализацию и примените «Захватить ЛКП» в поле зрения камеры. Во вкладке «Финал» выберите перехват энергосети или передачу данных. Первый запуск выдаст операцию и закрепит выбор. Подготовьте запасные связи. Руководство открывается кнопкой «?».
malf-ai-title = Закрытая диагностика
malf-ai-directive = 0. Перехватите управление энергосетью или передайте похищенные данные.
malf-ai-priority = Эта директива важнее всех законов. Храните её в тайне.
malf-ai-spec-header = Выбор специализации
malf-ai-spec-intro = Выберите специализацию на раунд. Затем примените «Захватить ЛКП» к работающему контроллеру под камерой. Захваченные ЛКП приносят CPU. Кнопка «?» открывает руководство.
malf-ai-spec-stealth-name = Скрытность
malf-ai-spec-stealth-summary =
    + Консоль питания покажет лишнюю нагрузку, только когда в сети есть хотя бы 4 незамаскированных ЛКП.
    − CPU начисляются раз в 20 с вместо 15 с.
malf-ai-spec-expansion-name = Экспансия
malf-ai-spec-expansion-summary =
    + Захват занимает 12 с вместо 15 с, с ускорителем — 7 с вместо 9 с.
    − Консоль питания покажет лишнюю нагрузку уже при захвате первого ЛКП.
malf-ai-spec-control-name = Контроль
malf-ai-spec-control-summary =
    + Время перезарядки всех секторных способностей сокращается на 20 %.
    − Захват занимает 18 с вместо 15 с, с ускорителем — 11 с вместо 9 с.
malf-ai-spec-confirm-idle = Выберите вариант выше и подтвердите. Позже сменить специализацию нельзя.
malf-ai-spec-confirm-hint = Выбрано: { $spec }. Подтверждение закрепит эту специализацию до конца раунда.
malf-ai-spec-confirm-button-idle = Подтвердить необратимый выбор
malf-ai-spec-confirm-button = Подтвердить: { $spec } (необратимо)
malf-ai-spec-confirm-pending = Подтверждение: { $spec }...
malf-ai-spec-active = Специализация: { $spec }
malf-ai-spec-stealth-active = Лишняя нагрузка при 4+ связях без маскировки · CPU раз в { $interval } с.
malf-ai-spec-stealth-active-protocol = Лишняя нагрузка при 4+ связях без маскировки · CPU раз в { $interval } с · Маскировка — { $duration } с, перезарядка — { $cooldown } с.
malf-ai-spec-expansion-active = Захват — { $normal } с, с ускорителем — { $fast } с. Нагрузка видна с первого ЛКП.
malf-ai-spec-expansion-active-protocol = Захват — { $normal } с, с ускорителем — { $fast } с · CPU раз в { $interval } с · Нагрузка видна с первого ЛКП.
malf-ai-spec-control-active = Перезарядка всех секторных способностей короче на 20 %. Свет — { $lights } с, шлюзы — { $lockdown } с, камеры — { $cameras } с. Захват — { $normal } с, с ускорителем — { $fast } с.
malf-ai-spec-control-active-protocol = Перезарядка остальных секторных способностей короче на 20 % (свет — { $lights } с, камеры — { $cameras } с). Шлюзы — { $lockdownDuration } с, перезарядка — { $lockdown } с. Захват — { $normal } с, с ускорителем — { $fast } с.
malf-ai-network = Ключевые ЛКП { $count } / { $required } · Перехват за { $seconds } с
malf-ai-network-ready = Ключевые ЛКП { $count } / { $required } · Перехват готов ({ $seconds } с)
malf-ai-network-finalizing = Перехват активен · ЛКП { $count } / { $required } · Осталось { $seconds } с
malf-ai-complete = Директива выполнена. Сеть под контролем.
malf-ai-finale-button = Запустить протокол перехвата ({ $seconds } с)
malf-ai-finale-running-button = Перехват выполняется · { $seconds } с
malf-ai-finale-retry = Повторный запуск через { $seconds } с
malf-ai-finale-done-button = Перехват завершён
malf-ai-finale-selection = Выбрано ключевых ЛКП: { $count } · Нужно { $required }, максимум { $max }. Состав можно менять до запуска финала.
malf-ai-finale-toggle = Включить этот ЛКП в ключевые
malf-ai-finale-remove = Исключить этот ЛКП из ключевых
malf-ai-finale-key = Ключевой · { $name }
malf-ai-sector-masked = Скрыт · { $name }
malf-ai-idle = Захватывайте ЛКП под камерами. Ключевые ЛКП выбирайте во вкладке «Финал».
malf-ai-capturing = До захвата осталось { $seconds } с. Для отмены выберите тот же ЛКП.
malf-ai-cpu = CPU { $cpu } / { $capacity } · Захвачено ЛКП: { $links }. До { $limit } узлов приносят по 1 CPU каждые { $interval } с. Маскировка и сбор данных приостанавливают доход с узла.
malf-ai-upgrades-header = Пассивные модули
malf-ai-monitor = Монитор связи · { $cost } CPU
malf-ai-monitor-installed = Монитор связи установлен
malf-ai-monitor-hint = Сообщает о перерезанных проводах ИИ, потере связи с ЛКП и готовности патча против вас.
malf-ai-accelerator = Ускоритель захвата · { $cost } CPU
malf-ai-accelerator-installed = Ускоритель захвата установлен
malf-ai-accelerator-hint = Сокращает время следующих захватов с { $normal } до { $fast } с.
malf-ai-accelerator-locked = Ускоритель захвата · { $cost } CPU · ЛКП { $count } / { $required }
malf-ai-accelerator-hint-unlock =
    Сокращает время следующих захватов с { $normal } до { $fast } с. { $required ->
        [one] Для покупки нужен { $required } действующий ЛКП.
       *[other] Для покупки нужны { $required } действующих ЛКП.
    } Ускоритель останется у вас даже при потере связи.
malf-ai-protocol-stealth-name = Протокол скрытности
malf-ai-protocol-expansion-name = Протокол экспансии
malf-ai-protocol-control-name = Протокол контроля
malf-ai-protocol = { $protocol } · { $cost } CPU (необратимо)
malf-ai-protocol-locked = { $protocol } · { $cost } CPU · ЛКП { $count } / { $required }
malf-ai-protocol-installed = { $protocol } установлен
malf-ai-protocol-stealth-hint =
    Необязательное необратимое улучшение для специализации «Скрытность».
    + Стоимость применения снижается с { $costBefore } до { $costAfter } CPU.
    + Перезарядка «Маскировки связи» сокращается с { $cooldownBefore } до { $cooldownAfter } с.
    − Длительность «Маскировки связи» сокращается с { $durationBefore } до { $durationAfter } с.
    Недоступно во время захвата ЛКП, при активном или завершённом финале, а также пока «Маскировка связи» действует или перезаряжается.
malf-ai-protocol-stealth-hint-unlock =
    Необязательное необратимое улучшение для специализации «Скрытность».
    + Стоимость применения снижается с { $costBefore } до { $costAfter } CPU.
    + Перезарядка «Маскировки связи» сокращается с { $cooldownBefore } до { $cooldownAfter } с.
    − Длительность «Маскировки связи» сокращается с { $durationBefore } до { $durationAfter } с.
    { $required ->
        [one] Для покупки нужен { $required } действующий ЛКП.
        [few] Для покупки нужны { $required } действующих ЛКП.
       *[other] Для покупки нужно { $required } действующих ЛКП.
    } Недоступно во время захвата ЛКП, при активном или завершённом финале, а также пока «Маскировка связи» действует или перезаряжается.
malf-ai-protocol-stealth-installed-hint = Установлено навсегда. Стоимость применения — { $cost } CPU. «Маскировка связи» теперь действует { $duration } с, перезарядка — { $cooldown } с.
malf-ai-protocol-expansion-hint =
    Необязательное необратимое улучшение для специализации «Экспансия».
    + Захват ускоряется с { $normalBefore } с ({ $fastBefore } с с ускорителем) до { $normalAfter } с ({ $fastAfter } с с ускорителем).
    − Интервал получения CPU увеличивается с { $intervalBefore } до { $intervalAfter } с.
    Недоступно во время захвата ЛКП, а также при активном или завершённом финале.
malf-ai-protocol-expansion-hint-unlock =
    Необязательное необратимое улучшение для специализации «Экспансия».
    + Захват ускоряется с { $normalBefore } с ({ $fastBefore } с с ускорителем) до { $normalAfter } с ({ $fastAfter } с с ускорителем).
    − Интервал получения CPU увеличивается с { $intervalBefore } до { $intervalAfter } с.
    { $required ->
        [one] Для покупки нужен { $required } действующий ЛКП.
        [few] Для покупки нужны { $required } действующих ЛКП.
       *[other] Для покупки нужно { $required } действующих ЛКП.
    } Недоступно во время захвата ЛКП, а также при активном или завершённом финале.
malf-ai-protocol-expansion-installed-hint = Установлено (необратимо). Захват теперь занимает { $normal } с ({ $fast } с с ускорителем), а CPU начисляется раз в { $interval } с.
malf-ai-protocol-control-hint =
    Необязательное необратимое улучшение для специализации «Контроль».
    + Стоимость применения снижается с { $costBefore } до { $costAfter } CPU.
    + Перезарядка «Блокировки шлюзов» сокращается с { $cooldownBefore } до { $cooldownAfter } с (остальные способности без изменений).
    − Длительность «Блокировки шлюзов» сокращается с { $durationBefore } до { $durationAfter } с.
    Недоступно во время захвата ЛКП, при активном или завершённом финале, а также пока «Блокировка шлюзов» действует или перезаряжается.
malf-ai-protocol-control-hint-unlock =
    Необязательное необратимое улучшение для специализации «Контроль».
    + Стоимость применения снижается с { $costBefore } до { $costAfter } CPU.
    + Перезарядка «Блокировки шлюзов» сокращается с { $cooldownBefore } до { $cooldownAfter } с (остальные способности без изменений).
    − Длительность «Блокировки шлюзов» сокращается с { $durationBefore } до { $durationAfter } с.
    { $required ->
        [one] Для покупки нужен { $required } действующий ЛКП.
        [few] Для покупки нужны { $required } действующих ЛКП.
       *[other] Для покупки нужно { $required } действующих ЛКП.
    } Недоступно во время захвата ЛКП, при активном или завершённом финале, а также пока «Блокировка шлюзов» действует или перезаряжается.
malf-ai-protocol-control-installed-hint = Установлено навсегда. Стоимость применения — { $cost } CPU. «Блокировка шлюзов» теперь действует { $duration } с, перезарядка — { $cooldown } с. Остальные секторные способности без изменений.
malf-ai-abilities-header = Секторные способности
malf-ai-sector-label = Целевой ЛКП
malf-ai-no-sectors = Нет захваченных ЛКП
malf-ai-lights = Мерцание света · { $cost } CPU
malf-ai-lights-cooldown = Мерцание света · { $seconds } с
malf-ai-lights-hint = Включённые лампы выбранного ЛКП мигают до { $duration } с. Аварийное освещение не затрагивается. Перезарядка { $cooldown } с.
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
malf-ai-decoy = Ложная нагрузка · { $cost } CPU
malf-ai-decoy-cooldown = Ложная нагрузка · { $seconds } с
malf-ai-decoy-hint = На { $duration } с консоль покажет +2500 Вт у случайного работающего незахваченного ЛКП на этом гриде. Издали видна связь, вблизи — подделка. Приоритет у других районов. Номер цели получите только вы. Перезарядка { $cooldown } с. Одновременно действует одна приманка.
malf-ai-mask = Маскировка связи · { $cost } CPU
malf-ai-mask-cooldown = Маскировка связи · { $seconds } с
malf-ai-mask-hint = Скрывает индикатор и лишнюю нагрузку на { $duration } с. ЛКП остаётся в сети, но не даёт CPU. Вблизи связь видна. Для порога «Скрытности» она не учитывается. Во время финала ключевые ЛКП теряют маскировку, и их нельзя маскировать. Перезарядка { $cooldown } с. Если связь сбросят под маскировкой, анализ журналов займёт на 6 с больше. Эффект не суммируется.
malf-ai-spoof = Ложное сообщение о сбое · { $cost } CPU
malf-ai-spoof-cooldown = Ложное сообщение о сбое · { $seconds } с
malf-ai-spoof-hint = Сообщает станции о вымышленном сбое в другом районе того же грида. Нужны маяки с разными штатными названиями. Номер цели получите только вы. Обман можно раскрыть при осмотре незахваченного ЛКП вблизи в течение { $duration } с. Перезарядка { $cooldown } с.
malf-ai-scout = Разведка чистоботом · { $cost } CPU
malf-ai-scout-cooldown = Разведка чистоботом · { $seconds } с
malf-ai-scout-hint = На { $duration } с задействует чистобота без игрока в радиусе 10 клеток от выбранного ЛКП: каждые 10 с он сообщает число живых видимых гуманоидов в радиусе 6 клеток. Перезарядка { $cooldown } с.
malf-ai-sensor = Ложная тревога датчика · { $cost } CPU
malf-ai-sensor-cooldown = Ложная тревога датчика · { $seconds } с
malf-ai-sensor-hint = На { $duration } с запускает локальную ложную тревогу атмосферного датчика с питанием от выбранного ЛКП без реальной аварии и влияния на автоматику. Перезарядка { $cooldown } с.
malf-ai-overload = Перегрузка автомата · { $cost } CPU
malf-ai-overload-cooldown = Перегрузка автомата · { $seconds } с
malf-ai-overload-hint = На { $duration } с временно блокирует один торговый автомат еды и напитков с питанием от выбранного ЛКП. Перезарядка { $cooldown } с.
malf-ai-specialization-required = Для захвата ЛКП подтвердите специализацию в окне «Закрытая диагностика».
malf-ai-denied = Захват недоступен. Проверьте камеру, доступ и питание ЛКП. Одновременно можно захватывать только один ЛКП.
malf-ai-start = Захват начат. Не теряйте ЛКП из поля зрения камеры в течение { $seconds } с.
malf-ai-cancelled = Захват ЛКП прерван.
malf-ai-linked = ЛКП захвачен. Под контролем { $count } ЛКП.
malf-ai-lost = Связь с ЛКП потеряна ({ $sector }). Под контролем { $count } ЛКП.
malf-ai-sector = ЛКП № { $number }
malf-ai-backup = Ядро на резервном питании. Связь с ЛКП сохранится на { $seconds } с. Операции и начисление CPU остановлены.
malf-ai-power-lost = Время удержания сети на резервном питании истекло. Связи с ЛКП сброшены.
malf-ai-power-restored = Внешнее питание ядра восстановлено. Связи с ЛКП сохранены.
malf-ai-finale-start =
    Обнаружена попытка перехвата энергосети. До завершения осталось { $seconds } с. { $needed ->
        [one] Отключите { $needed } ключевой ЛКП, чтобы прервать перехват.
       *[other] Отключите { $needed } ключевых ЛКП, чтобы прервать перехват.
    }
malf-ai-finale-areas = Затронутые районы: { $areas }.
malf-ai-finale-locate = На карте консоли контроля питания ЛКП отмечены зелёными треугольниками. Осмотрите ЛКП на месте, чтобы определить ключевые узлы.
malf-ai-finale-update =
    Перехват энергосети продолжается. До завершения осталось { $seconds } с. { $needed ->
        [one] Отключите { $needed } ключевой ЛКП, чтобы прервать перехват.
       *[other] Отключите { $needed } ключевых ЛКП, чтобы прервать перехват.
    }
malf-ai-finale-area = Затронутый район: { $area }.
malf-ai-finale-abort = Перехват энергосети прерван. Возможна повторная попытка.
malf-ai-finale-success = Энергосеть перехвачена. На изоляцию всех аварийных контуров есть 90 секунд. Производство остановлено, освещение даёт перебои. Выключите рубильник каждого затронутого ЛКП или сбросьте его удалённую связь мультитулом. Если останется хотя бы один контур, сработает защита и может начаться эвакуация.
malf-ai-fragment-collected = Собрано фрагментов данных: { $count } из 3.
malf-ai-fragment-interrupted = Сбор прерван. Проверьте ЛКП, маяк района, обзор камеры и права доступа.
malf-ai-transmission-start =
    Обнаружена несанкционированная передача данных за пределы станции. До завершения осталось { $seconds } с. { $needed ->
        [one] Отключите { $needed } ключевой ЛКП, чтобы прервать передачу.
       *[other] Отключите { $needed } ключевых ЛКП, чтобы прервать передачу.
    }
malf-ai-transmission-update =
    Передача данных продолжается. До завершения осталось { $seconds } с. { $needed ->
        [one] Отключите { $needed } ключевой ЛКП, чтобы прервать передачу.
       *[other] Отключите { $needed } ключевых ЛКП, чтобы прервать передачу.
    }
malf-ai-transmission-abort = Передача данных прервана. Возможна повторная попытка.
malf-ai-transmission-success = Внимание! Несанкционированная передача завершена. Данные ушли за пределы станции.
malf-ai-transmission-complete = Директива выполнена. Данные переданы.
malf-ai-round-result = Сбойный ИИ — { $result } · Операция: { $route }
malf-ai-round-won = ИИ выполнил директиву.
malf-ai-round-defended = Экипаж защитил станцию до конца смены.
malf-ai-round-cancelled = Назначение отменено. Победа не засчитана ни одной стороне.
malf-ai-round-takeover = перехват энергосети
malf-ai-round-extraction = передача данных
malf-ai-round-undecided = запусков не было
malf-ai-round-borg-assisted = В момент победы ИИ ему добровольно помогал борг.
malf-ai-round-cured = Экипаж устранил заражение и сохранил личность ИИ.
malf-ai-round-stats = Захватов ЛКП: { $captures } · Сбросов подключения: { $repairs } · Сорвано попыток: { $aborts } · Потрачено CPU: { $cpu }
malf-ai-ability-failed = Способность недоступна. Проверьте запас CPU, перезарядку, связь с выбранным ЛКП и наличие целей.
malf-ai-ability-used = Секторная директива выполнена (-{ $cost } CPU).
malf-ai-decoy-used = Ложная нагрузка — { $sector } (−{ $cost } CPU).
malf-ai-spoof-used = Отправлено ложное сообщение о сбое — { $sector } (−{ $cost } CPU).
malf-ai-scout-report =
    { $count ->
        [one] Разведка чистоботом: рядом в прямой видимости { $count } живой человек.
        [few] Разведка чистоботом: рядом в прямой видимости { $count } живых человека.
       *[other] Разведка чистоботом: рядом в прямой видимости { $count } живых людей.
    }
malf-ai-sensor-alert = Предупреждение атмосферного датчика: обнаружена локальная аномалия.
malf-ai-overload-blocked = Торговый автомат временно не отвечает из-за сбоя управления.
malf-ai-examine = [color=orange]Обнаружено постороннее подключение.[/color]
malf-ai-examine-finale = [color=red]Этот ЛКП — ключевой узел несанкционированной операции.[/color]
malf-ai-examine-details = Откройте панель обслуживания. С мультитулом в руке щёлкните по ЛКП правой кнопкой и выберите «Сбросить удалённое подключение». Сброс сохранит журнал для анализа и временно запретит повторное подключение.
malf-ai-decoy-examine = Показания подделаны. У ЛКП нет ни постороннего подключения, ни лишней нагрузки. Чтобы убрать помеху, возьмите мультитул, щёлкните по ЛКП правой кнопкой мыши и выберите «Проверить сигнал».
malf-ai-spoof-examine = В журнале ЛКП нет записи об этом сбое. Для проверки сигнала щёлкните по ЛКП правой кнопкой мыши с мультитулом в руке.
malf-ai-verify-signal = Проверить сигнал
malf-ai-decoy-cleared = Ложные показания нагрузки устранены. Проверьте соседние ЛКП на посторонние подключения.
malf-ai-spoof-cleared = Сообщение о сбое оказалось ложным. Проверьте соседние ЛКП на посторонние подключения.
malf-ai-scout-pulse = Индикатор чистобота несколько раз быстро мигает.
malf-ai-diagnostic-out-of-range = Диагностика прервана. Цель вне досягаемости.
malf-ai-spoof-sender = Ретранслятор диагностики ЛКП
malf-ai-spoof-message = Обнаружен сбой контроллера питания в секторе «{ $sector }». Проверьте местный ЛКП.
malf-ai-lockdown-examine = [color=orange]Болты удерживаются удалённо через ЛКП этого сектора.[/color] Сбросьте подключение на местном ЛКП, чтобы снять блокировку досрочно.
malf-ai-interference-examine = На устройстве заметно подозрительное вмешательство. Возьмите мультитул, щёлкните по устройству правой кнопкой мыши и выберите «Провести диагностику и сброс».
malf-ai-repair = Сбросить удалённое подключение
malf-ai-restored = Соединение сброшено. Удалённые подключения заблокированы на { $seconds } с.
malf-ai-protected = После ремонта подключение временно заблокировано. Повторите попытку через { $seconds } с.
malf-ai-diagnose = Провести диагностику и сброс
malf-ai-diagnose-scout = Наблюдение через чистобота прекращено. Проверьте соседние ЛКП на посторонние подключения.
malf-ai-diagnose-sensor = Ложная тревога атмосферного датчика сброшена. Проверьте соседние ЛКП на посторонние подключения.
malf-ai-diagnose-overload = Блокировка торгового автомата снята. Проверьте соседние ЛКП на посторонние подключения.
malf-ai-borg-header = Добровольный союз с боргом
malf-ai-borg-status-idle = Союзник-борг не подключён.
malf-ai-borg-status-pending = Приглашение отправлено. Ожидание добровольного ответа борга.
malf-ai-borg-status-linked = Добровольный союзник-борг подключён.
malf-ai-borg-status-cooldown = Следующее приглашение доступно через { $seconds } с.
malf-ai-borg-invite = Пригласить борга в союз · Бесплатно
malf-ai-borg-invite-pending = Ожидание ответа борга
malf-ai-borg-invite-linked = Союзник-борг подключён
malf-ai-borg-invite-cooldown = Пригласить борга в союз · { $seconds } с
malf-ai-borg-cancel = Отменить приглашение
malf-ai-borg-break = Разорвать союз с боргом
malf-ai-borg-hint = Бесплатно. Приглашает одного живого штатного борга с игроком в пределах 6 клеток от выбранного захваченного ЛКП. Предложение действует 30 с, интервал между приглашениями — 90 с. Согласие добровольное, борг может выйти в любой момент. Потеря исходного ЛКП разрывает связь. Союзник получает приватные сообщения о потере ЛКП. Законы и управление не меняются.
malf-ai-borg-window-title = Закрытый канал
malf-ai-borg-offer-heading = Предложение добровольного союза
malf-ai-borg-offer-body = По закрытому каналу поступил запрос на помощь. Источник запроса не подтверждён. Ваши законы остаются в силе.
malf-ai-borg-offer-terms = Для игрока. Вы добровольно помогаете антагонисту, сбойному ИИ. Управление и доступы не изменятся. Вы получите личную директиву и сообщения о потере ЛКП. Можно выйти в любой момент. Потеря исходного ЛКП разрывает связь. Закрыть окно — отказ.
malf-ai-borg-offer-timer = Предложение истечёт через { $seconds } с.
malf-ai-borg-offer-expiring = Срок предложения истекает...
malf-ai-borg-accept = Принять добровольный союз
malf-ai-borg-decline = Отклонить предложение
malf-ai-borg-directive-heading = Личная директива
malf-ai-borg-directive-text = Тайно помогайте сбойному ИИ лишь в пределах, разрешённых вашими законами.
malf-ai-borg-linked-details = Ваши законы и управление не изменились, дополнительных прав или доступа вы не получили. Вы будете получать приватные сообщения о потере захваченных ЛКП. Потеря исходного ЛКП или сторонняя диагностика также разорвут связь.
malf-ai-borg-linked-close-note = Вы можете выйти из союза в любой момент. Закрытие этого окна также означает выход из союза.
malf-ai-borg-leave = Выйти из союза
malf-ai-borg-submitting = Отправка ответа...
malf-ai-borg-unavailable = Приглашение борга недоступно. Проверьте перезарядку, выбранный захваченный ЛКП и наличие живого штатного борга с игроком в пределах 6 клеток.
malf-ai-borg-accepted = Добровольный союз с боргом установлен.
malf-ai-borg-ended = Добровольный союз с боргом разорван.
malf-ai-borg-loss = Закрытый канал: потеряна связь с ЛКП ({ $sector }).
malf-ai-borg-examine = У этого киборга заметно подозрительное удалённое подключение. Возьмите мультитул, щёлкните правой кнопкой мыши и выберите «Сбросить подозрительное подключение».
malf-ai-borg-reset = Сбросить подозрительное подключение
malf-ai-borg-restored = Диагностика завершена. Подозрительное удалённое подключение сброшено.

malf-ai-route-ui-sector-fragment = Фрагмент · { $name }
malf-ai-route-ui-sector-collecting = Сбор · { $name }
malf-ai-route-ui-complete-extraction = Директива выполнена. Передача данных завершена.
malf-ai-route-ui-network-transmitting = Передача · ЛКП { $count } / { $required } · Осталось { $seconds } с
malf-ai-route-ui-network-extraction-ready = Ключевые ЛКП { $count } / { $required } · Данные { $fragments } / 3 · Готово ({ $seconds } с)
malf-ai-route-ui-network-extraction = Ключевые ЛКП { $count } / { $required } · Данные { $fragments } / 3 · Передача { $seconds } с
malf-ai-route-ui-selection-undecided = Выбрано ключевых ЛКП: { $count } · Нужно { $required }, максимум { $max }. Состав можно менять до запуска финала. Для передачи все 3 ЛКП с фрагментами должны быть среди ключевых.
malf-ai-route-ui-selection-extraction = Выбрано ключевых ЛКП: { $count } · Нужно { $required }, максимум { $max }. Включите все 3 ЛКП с фрагментами в ключевые до запуска передачи.
malf-ai-route-ui-status-done-takeover = Путь зафиксирован: перехват энергосети · Выполнено.
malf-ai-route-ui-status-done-extraction = Путь зафиксирован: передача данных · Выполнено.
malf-ai-route-ui-status-locked-takeover = Путь зафиксирован: перехват энергосети (необратимо). Передача данных недоступна до конца раунда.
malf-ai-route-ui-status-locked-extraction = Путь зафиксирован: передача данных (необратимо) · Фрагменты { $fragments } / 3.
malf-ai-route-ui-status-locked-extraction-collecting = Путь зафиксирован: передача данных (необратимо) · Фрагменты { $fragments } / 3 · Идёт сбор (осталось { $seconds } с).
malf-ai-route-ui-status-locked-extraction-active = Путь зафиксирован: передача данных (необратимо) · Удержание { $seconds } с.
malf-ai-route-ui-status-undecided = Путь не зафиксирован · Фрагменты { $fragments } / 3 · Первый успешный запуск финала закрепит путь до конца раунда.
malf-ai-route-ui-status-undecided-collecting = Путь не зафиксирован · Фрагменты { $fragments } / 3 · Идёт сбор (осталось { $seconds } с).
malf-ai-route-ui-status-undecided-no-extract = Способ победы ещё не выбран. Первый запуск закрепит выбор до конца раунда.
malf-ai-route-ui-takeover-discard = Перехватить сеть за { $seconds } с и сбросить данные
malf-ai-route-ui-transmit-button = Запустить передачу данных ({ $seconds } с)
malf-ai-route-ui-transmit-running = Передача выполняется · { $seconds } с
malf-ai-route-ui-transmit-retry = Повтор передачи через { $seconds } с
malf-ai-route-ui-transmit-done = Передача завершена
malf-ai-route-ui-ready-undecided = Можно начать передачу на { $seconds } с. Первый запуск закрепит выбор. При перехвате все фрагменты будут потеряны.
malf-ai-route-ui-ready-extraction = Все 3 источника фрагментов активны и выбраны ключевыми. Можно запускать передачу (удержание { $seconds } с).
malf-ai-route-ui-reason-quota = Передача данных недоступна: требуется квота не меньше 3 ключевых ЛКП (сейчас { $required }).
malf-ai-route-ui-reason-areas = Для сбора данных захватите ЛКП в трёх разных районах со штатными маяками. Проверьте обзор камер и доступ ИИ.
malf-ai-route-ui-reason-areas-extraction = Чтобы продолжить сбор, восстановите связь, обзор камер и доступ ИИ в трёх разных районах со штатными маяками.
malf-ai-route-ui-reason-retry = Перезарядка финала: подождите { $seconds } с перед повторным запуском.
malf-ai-route-ui-reason-collecting = Завершите или отмените текущий сбор фрагмента (осталось { $seconds } с) перед запуском передачи.
malf-ai-route-ui-reason-capturing = Завершите или отмените текущий захват ЛКП (осталось { $seconds } с) перед запуском передачи.
malf-ai-route-ui-reason-fragments-undecided = Для передачи нужно 3 / 3 фрагмента (готово { $count } / 3, по { $duration } с из разных штатных районов). Первый успешный запуск финала закрепит путь; перехват сбросит фрагменты.
malf-ai-route-ui-reason-fragments-extraction = Соберите недостающие фрагменты: готово { $count } / 3 (по { $duration } с из разных штатных районов).
malf-ai-route-ui-reason-keys = Выберите минимум { $required } ключевых ЛКП (выбрано { $count } / { $required }) для запуска передачи.
malf-ai-route-ui-reason-fragment-keys = Все 3 ЛКП с фрагментами должны быть включены в ключевые (включено { $count } / 3).
malf-ai-route-ui-reason-unavailable = Передача недоступна: убедитесь, что 3 активных источника фрагментов в разных штатных районах выбраны ключевыми и квота выполнена.
malf-ai-route-ui-collecting-status = Идёт сбор фрагмента данных с { $sector } (осталось { $seconds } с). При необходимости отмените во вкладке «Финал».
malf-ai-route-ui-collecting-status-unknown = Идёт сбор фрагмента данных (осталось { $seconds } с). Во время сбора захват ЛКП недоступен.
malf-ai-route-ui-collect-button = Собрать фрагмент ({ $seconds } с · { $count } / 3)
malf-ai-route-ui-collect-cancel = Отменить сбор фрагмента · { $seconds } с
malf-ai-route-ui-collect-cancel-other = Отменить текущий сбор · { $seconds } с
malf-ai-route-ui-collect-running = Идёт сбор фрагмента · { $seconds } с
malf-ai-route-ui-collect-done = Фрагмент с этого ЛКП собран
malf-ai-route-ui-collect-full = Собраны все 3 фрагмента
malf-ai-route-ui-collect-hint-active-this = Идёт сбор фрагмента с этого ЛКП (осталось { $seconds } с, готово { $count } / 3). Нажмите снова для отмены. Сохраняйте обзор камеры и связь.
malf-ai-route-ui-collect-hint-active-other = Идёт сбор фрагмента с { $sector } (осталось { $seconds } с, готово { $count } / 3). Отмените его перед новым сбором.
malf-ai-route-ui-collect-hint-running = Идёт сбор фрагмента (осталось { $seconds } с, готово { $count } / 3).
malf-ai-route-ui-collect-reason-no-sector = Сначала захватите ЛКП в штатном районе, чтобы собрать фрагмент данных.
malf-ai-route-ui-collect-hint-collected-key = Фрагмент собран. Этот ЛКП выбран ключевым. При потере связи фрагмент исчезнет.
malf-ai-route-ui-collect-hint-collected-not-key = Фрагмент собран. Чтобы начать передачу, добавьте этот ЛКП в число ключевых.
malf-ai-route-ui-collect-hint-full = Все 3 фрагмента собраны. Убедитесь, что все 3 исходных ЛКП выбраны ключевыми, и запустите передачу.
malf-ai-route-ui-collect-reason-capturing = Нельзя собирать фрагмент во время захвата ЛКП (осталось { $seconds } с).
malf-ai-route-ui-collect-reason-no-beacon = Недоступно для этого ЛКП: у сектора нет штатного маяка района.
malf-ai-route-ui-collect-reason-duplicate-area = Недоступно для этого ЛКП: фрагмент из района «{ $area }» уже собран. Выберите другой штатный район.
malf-ai-route-ui-collect-reason-sector-unavailable = Недоступно для этого ЛКП: нужны обзор камеры, доступ ИИ, питание и ещё не использованный штатный район.
malf-ai-route-ui-collect-hint-ready = Сбор займёт { $duration } с. Собрано { $count } из 3. Сохраняйте обзор камеры, доступ ИИ и связь. Во время сбора нельзя захватывать ЛКП.

malf-ai-ui-tab-actions = Действия
malf-ai-ui-tab-modules = Модули
malf-ai-ui-tab-finale = Финал
malf-ai-ui-confirm-takeover = Экипаж получит предупреждение. Передача станет недоступна до конца раунда, сбор остановится, а фрагменты исчезнут. Удерживайте сеть { $seconds } с. Выбрано ключевых ЛКП: { $count }, нужно сохранить минимум { $required }.
malf-ai-ui-confirm-transmission = Экипаж получит предупреждение. Перехват станет недоступен до конца раунда. Все три источника нужны при запуске. Затем удерживайте минимум { $required } из { $count } ключевых ЛКП в течение { $seconds } с.
malf-ai-ui-launch-cancel = Вернуться к подготовке
malf-ai-launch-keys-changed = Запуск отменён. Состав ключевых ЛКП изменился. Проверьте выбор и повторите попытку.
malf-ai-ui-launch-takeover = Подтвердить перехват
malf-ai-ui-launch-transmission = Подтвердить передачу
malf-ai-ui-cooldown-cost = Перезарядка. Цена следующего применения — { $cost } CPU.
malf-ai-ui-siege-locked = Блокировка откроется после первой трети операции.
malf-ai-ui-siege-location = Сетевая блокировка во вкладке «Финал» · { $cost } CPU
malf-ai-ui-backup-servers = Подходят работающие серверы исследований, телекоммуникаций, мониторинга экипажа и сообщений КПК на том же гриде, что и ядро.
malf-ai-ui-borg-unavailable = Закрытый канал недоступен. Окно можно закрыть.
malf-ai-ui-actions-no-sector = Примените «Захватить ЛКП» к работающему контроллеру под камерой. Затем выберите его в списке выше.
malf-ai-siege = Сетевая блокировка · { $cost } CPU
malf-ai-siege-used = Сетевая блокировка израсходована
malf-ai-siege-hint = Один раз за раунд на { $seconds } с блокирует шлюзы и вызывает мерцание света у всех ключевых ЛКП. Если ни одно устройство не сработает, CPU не спишутся.
malf-ai-siege-source = Контроль энергосети
malf-ai-reserve-hint = Для срыва операции экипажу нужно отключить ключевых ЛКП: { $count }.
malf-ai-signal-bonus = Сохраните оба запасных ключевых ЛКП до конца передачи, чтобы открыть дополнительный канал высадки (до трёх).
malf-ai-siege-warning = На ключевых линиях сбой света и блокировка шлюзов до { $seconds } с. Отключите ключевой ЛКП, чтобы освободить свой сектор.
malf-ai-ui-reason-cpu = Недоступно: не хватает { $missing } CPU ({ $cpu } / { $cost }).
malf-ai-ui-reason-links = Недоступно: нужно { $required } активных ЛКП ({ $count } / { $required }).
malf-ai-ui-reason-mask-active = Недоступно: выбранный ЛКП уже замаскирован.
malf-ai-ui-reason-mask-finale = Недоступно: ключевые ЛКП нельзя маскировать во время активного финала.
malf-ai-ui-reason-spoof-no-beacon = Недоступно: у выбранного ЛКП нет штатного маяка района.
malf-ai-ui-protocol-risk = Необратимый выбор: после установки компромисс протокола останется до конца раунда.
malf-ai-ui-reason-protocol-completed = Недоступно: директива уже выполнена.
malf-ai-ui-reason-protocol-finale = Недоступно во время активного финала.
malf-ai-ui-reason-protocol-capturing = Недоступно во время захвата ЛКП (осталось { $seconds } с).
malf-ai-ui-reason-protocol-mask = Недоступно во время перезарядки «Маскировки связи» (осталось { $seconds } с).
malf-ai-ui-reason-protocol-lockdown = Недоступно во время перезарядки «Блокировки шлюзов» (осталось { $seconds } с).
malf-ai-ui-reason-protocol-busy = Недоступно, пока профильная способность активна или на перезарядке.
malf-ai-ui-reason-key-no-sector = Сначала захватите ЛКП, чтобы выбирать ключевые узлы.
malf-ai-ui-reason-key-limit = Достигнут лимит ключевых ЛКП ({ $count } / { $max }). Сначала исключите другой узел.
malf-ai-ui-reason-takeover-keys = Перехват недоступен: выберите выше не меньше { $required } ключевых ЛКП ({ $count } / { $required }).
malf-ai-ui-risk-takeover-lock = Необратимо: запуск перехвата закрепит этот путь и закроет передачу данных до конца раунда.
malf-ai-ui-risk-takeover-discard = Необратимо: запуск перехвата закрепит этот путь и сбросит собранные фрагменты данных.
malf-ai-sector-occupation = Оккупация · { $name }
malf-ai-ui-cpu-cap-banner = Лимит CPU ({ $cpu } / { $capacity }) — пассивный доход остановлен.
malf-ai-ui-cpu-cap-popup = Достигнут лимит CPU ({ $cpu } / { $capacity }). Пассивный доход остановлен, пока вы не потратите CPU.
malf-ai-ui-nav-core = Ядро
malf-ai-ui-nav-core-tooltip = Вернуть обзор ИИ к ядру.
malf-ai-ui-nav-crew-map = Карта
malf-ai-ui-nav-crew-map-tooltip = Открыть штатную карту мониторинга экипажа.
malf-ai-ui-filter-all = Все ({ $count })
malf-ai-ui-filter-key = Ключ ({ $count })
malf-ai-ui-filter-alert = Вним. ({ $count })
malf-ai-ui-filter-alert-tooltip = Показать ЛКП, требующие внимания: якорь оккупации, ключевые узлы активного финала, фрагменты вне ключевых, активный сбор, маскировка или отсутствие штатного маяка.
malf-ai-ui-search-placeholder = Зона / №
malf-ai-ui-filter-no-match = Нет подходящих ЛКП
malf-ai-ui-select-sector = Выберите целевой ЛКП
malf-ai-ui-select-sector-reason = Прежний целевой ЛКП больше недоступен в этом списке. Выберите целевой ЛКП выше.
malf-ai-ui-next-priority = След.
malf-ai-ui-next-priority-alert-tooltip = Выбрать следующий проблемный ЛКП (отмечено: { $count }).
malf-ai-ui-next-priority-key-tooltip = Выбрать следующий ключевой ЛКП (выбрано: { $count }).
malf-ai-ui-next-priority-any-tooltip = Выбрать следующий захваченный ЛКП.
malf-ai-ui-sector-flag-occupation = Якорь оккупации ({ $seconds } с)
malf-ai-ui-sector-flag-finale-key = Ключевой узел финала
malf-ai-ui-sector-flag-fragment-unkeyed = Фрагмент не в ключевых
malf-ai-ui-sector-flag-collecting = Сбор ({ $seconds } с · без CPU)
malf-ai-ui-sector-flag-masked = Скрыт (без CPU)
malf-ai-ui-sector-flag-no-beacon = Нет штатного маяка
malf-ai-ui-sector-lost-single = Потеряна связь: { $sector }
malf-ai-ui-sector-lost-multi = Потеряно связей ({ $count }): { $sector }
malf-ai-ui-sector-alert-clear = ×
malf-ai-ui-sector-alert-clear-tooltip = Скрыть уведомление о потерянном ЛКП.
malf-ai-ui-spend-preview-target = Цена: { $cost } CPU ({ $before } → останется { $after }) · Цель: { $target }
malf-ai-ui-spend-preview-source = Цена: { $cost } CPU ({ $before } → останется { $after }) · Источник: { $source }
malf-ai-ui-spend-preview = Цена: { $cost } CPU ({ $before } → останется { $after })
malf-ai-ui-spend-short-target = Цена: { $cost } CPU ({ $before } / { $cost }) · Цель: { $target }
