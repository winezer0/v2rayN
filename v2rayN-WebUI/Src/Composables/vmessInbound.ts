export function vmessInboundPortError(vmess: Record<string, unknown>): string {
  if (!vmess.enabled) return ''
  const port = Number(vmess.port)
  return Number.isInteger(port) && port >= 1 && port <= 65535 ? '' : 'settings.vmessPortRequired'
}
