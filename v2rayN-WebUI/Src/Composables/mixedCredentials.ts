function randomToken(bytes: number): string {
  const random = globalThis.crypto.getRandomValues(new Uint8Array(bytes))
  return btoa(String.fromCharCode(...random)).replaceAll('+', '-').replaceAll('/', '_').replaceAll('=', '')
}

export function generateMixedUsername(): string {
  return 'user_' + randomToken(9)
}

export function generateMixedPassword(): string {
  return randomToken(24)
}
