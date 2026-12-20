from pathlib import Path
from io import BytesIO
import cairosvg
from PIL import Image

root = Path(__file__).parent
svg = (root / "icon.svg").read_bytes()
png = cairosvg.svg2png(bytestring=svg, output_width=512, output_height=512)
image = Image.open(BytesIO(png)).convert("RGBA")
image.save(root / "app.ico", format="ICO", sizes=[(16,16),(24,24),(32,32),(48,48),(64,64),(128,128),(256,256)])
