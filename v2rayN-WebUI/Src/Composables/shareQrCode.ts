import QRCode from 'qrcode'

// Keep a four-module quiet zone, and render SVG paths without embedding the secret as markup.
export function createShareQrCode(value: string): { size: number; path: string } | null {
  if (!value) return null
  const { modules } = QRCode.create(value, { errorCorrectionLevel: 'M' })
  const margin = 4
  const path: string[] = []
  for (let y = 0; y < modules.size; y++) {
    for (let x = 0; x < modules.size; x++) {
      if (modules.get(y, x)) path.push(`M${x + margin} ${y + margin}h1v1h-1z`)
    }
  }
  return { size: modules.size + margin * 2, path: path.join('') }
}
