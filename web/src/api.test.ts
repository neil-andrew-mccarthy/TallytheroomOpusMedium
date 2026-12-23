import { afterEach, describe, expect, it, vi } from 'vitest'
import { api, slugify } from './api'

describe('slugify', () => {
  it.each([
    ['Leeds Training Co.', 'leeds-training-co'],
    ["Sarah's Café & Courses", 'sarahs-cafe-and-courses'],
    ['  --  ', ''],
    ['a'.repeat(49) + ' bc', 'a'.repeat(49)],
  ])('%s', (name, slug) => expect(slugify(name)).toBe(slug))
})

describe('api', () => {
  afterEach(() => vi.unstubAllGlobals())
  const reply = (status: number, body: unknown) =>
    vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify(body), { status })))

  it('exposes field errors', async () => {
    reply(409, { errors: { slug: ['Taken.'] } })
    await expect(api('POST', '/x', {})).rejects.toMatchObject({ status: 409, fields: { slug: 'Taken.' } })
  })
  it('hides server error details', async () => {
    reply(500, { title: 'NullReferenceException' })
    await expect(api('GET', '/x')).rejects.toThrow('Something went wrong. Please try again.')
  })
})
