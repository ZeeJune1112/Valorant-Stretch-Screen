from collections import deque
from pathlib import Path

from PIL import Image


ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "assets" / "logo-source.png"
PNG_OUTPUT = ROOT / "assets" / "logo.png"
ICO_OUTPUT = ROOT / "assets" / "logo.ico"


def connected_background_mask(image: Image.Image) -> set[tuple[int, int]]:
    """Find the light canvas connected to an outer edge, excluding the white V."""
    rgb = image.convert("RGB")
    width, height = rgb.size
    queue: deque[tuple[int, int]] = deque()
    visited: set[tuple[int, int]] = set()

    for x in range(width):
        queue.append((x, 0))
        queue.append((x, height - 1))
    for y in range(height):
        queue.append((0, y))
        queue.append((width - 1, y))

    while queue:
        x, y = queue.popleft()
        if x < 0 or y < 0 or x >= width or y >= height or (x, y) in visited:
            continue
        r, g, b = rgb.getpixel((x, y))
        # The source is grayscale. A low threshold keeps the black rounded tile
        # opaque while including its anti-aliased edge in the extracted mask.
        if max(r, g, b) - min(r, g, b) > 8 or max(r, g, b) <= 8:
            continue
        visited.add((x, y))
        queue.extend(((x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1)))
    return visited


def main() -> None:
    image = Image.open(SOURCE).convert("RGBA")
    background = connected_background_mask(image)
    pixels = image.load()
    for x, y in background:
        r, g, b, _ = pixels[x, y]
        brightness = max(r, g, b)
        # Convert the white canvas and grayscale edge blend into transparent
        # black. This preserves the original black tile silhouette exactly.
        pixels[x, y] = (0, 0, 0, 255 - brightness)

    image.save(PNG_OUTPUT, optimize=True)
    icon_base = image.resize((256, 256), Image.Resampling.LANCZOS)
    icon_base.save(
        ICO_OUTPUT,
        format="ICO",
        sizes=[(16, 16), (20, 20), (24, 24), (32, 32), (40, 40), (48, 48), (64, 64), (128, 128), (256, 256)],
    )


if __name__ == "__main__":
    main()
