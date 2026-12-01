"""Генерация тестового чертежа examples/sample-survey-points.dxf для ручной проверки команды BUILDTIN.

Чертёж содержит «коридорную» съёмку вдоль изогнутой оси дороги:
  * отметки однострочным текстом (TEXT) с разными вариантами выравнивания и записи числа
    («154.20», «+154.20», «154,20 м», «H=154.2»);
  * отметки многострочным текстом (MTEXT) с кодами форматирования (цвет, шрифт);
  * несколько некорректных текстов без числа (должны быть пропущены и посчитаны);
  * дубликаты точек в плане (должны быть отброшены дедупликацией).

Запуск: python examples/generate_sample_dxf.py  (требуется пакет ezdxf)
"""
import math
import os
import sys

import ezdxf
from ezdxf.enums import TextEntityAlignment

HERE = os.path.dirname(os.path.abspath(__file__))
OUTPUT = os.path.join(HERE, "sample-survey-points.dxf")
# Ожидаемые точки (X;Y;Z), которые плагин должен извлечь из чертежа, — используются в модульных тестах.
OUTPUT_CSV = os.path.join(HERE, "sample-survey-points.csv")

# Базовые координаты, имитирующие местную систему координат.
BASE_X = 452_000.0
BASE_Y = 7_301_000.0


def elevation(x: float, y: float) -> float:
    """Гладкий рельеф: уклон вдоль оси и поперечный «лоток»."""
    return 150.0 + 0.02 * x + 0.5 * math.sin(x / 40.0) + 0.002 * (y ** 2) / 10.0


def main() -> int:
    doc = ezdxf.new("R2010")
    msp = doc.modelspace()

    formats = [
        lambda z: f"{z:.2f}",
        lambda z: f"+{z:.2f}",
        lambda z: f"{z:.2f}".replace(".", ",") + " м",
        lambda z: f"H={z:.2f}",
    ]
    alignments = [
        TextEntityAlignment.LEFT,
        TextEntityAlignment.MIDDLE_CENTER,
        TextEntityAlignment.BOTTOM_RIGHT,
        TextEntityAlignment.TOP_LEFT,
    ]

    count = 0
    expected = []
    # Коридор: 41 поперечник через 10 м, 5 точек на поперечнике шириной 20 м, ось изогнута дугой.
    for i in range(41):
        s = i * 10.0
        angle = s / 400.0
        cx = 400.0 * math.sin(angle)
        cy = 400.0 * (1.0 - math.cos(angle))
        nx, ny = -math.sin(angle), math.cos(angle)
        for j, offset in enumerate((-10.0, -5.0, 0.0, 5.0, 10.0)):
            x = cx + nx * offset
            y = cy + ny * offset
            z = elevation(s, offset)
            wx, wy = BASE_X + x, BASE_Y + y
            if (i + j) % 3 == 0:
                content = "{\\C1;\\fArial|b1;" + f"{z:.2f}" + "}"
                msp.add_mtext(content, dxfattribs={"insert": (wx, wy), "char_height": 0.8})
            else:
                k = (i + j) % 4
                msp.add_text(formats[k](z), height=0.8).set_placement((wx, wy), align=alignments[k])
            expected.append((wx, wy, round(z, 2)))
            count += 1

    # Некорректные тексты (без числа) — должны быть пропущены.
    for k, text in enumerate(("Рп", "нет отм.", "H=")):
        msp.add_text(text, height=0.8).set_placement((BASE_X + 30.0 * k, BASE_Y - 30.0))

    # Дубликат в плане первой точки коридора (0; -10) с отличием меньше 0.0001 — должен быть отброшен.
    msp.add_text("999.99", height=0.8).set_placement((BASE_X + 0.00001, BASE_Y - 10.0 + 0.00002))
    expected.append((BASE_X + 0.00001, BASE_Y - 10.0 + 0.00002, 999.99))

    doc.saveas(OUTPUT)
    with open(OUTPUT_CSV, "w", encoding="utf-8", newline="\n") as f:
        f.write("X;Y;Z\n")
        for x, y, z in expected:
            f.write(f"{x:.6f};{y:.6f};{z:.2f}\n")
    print(f"Saved {OUTPUT}: {count} survey points, 3 invalid texts, 1 duplicate")
    return 0


if __name__ == "__main__":
    sys.exit(main())
