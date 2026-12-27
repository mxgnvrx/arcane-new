-protection = урон { $protect ->
    [true] снижен
   *[false] [color=red]увеличен[/color]
} на [color=lightblue]{ TOSTRING($value, "F1") }%[/color].
armor-coefficient-value-trauma = - [color=yellow]{ $type }[/color]: { -protection(protect: $protect, value: $value) }
stamina-resistance-coefficient-value-trauma = - [color=lightyellow]Выносливость[/color]: { -protection(protect: $protect, value: $value) }
armor-damage-type-ballistic = Баллистический

# Arcane
armor-point-blank-examine = При точном попадании с расстояния до { $range } м защита [color=red]умножается на { $multiplier }[/color].
