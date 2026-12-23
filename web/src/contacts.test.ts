import { describe, expect, it } from 'vitest'
import { displayName, formatDate, query } from './api'
import { mappingProblem } from './pages/Import'

describe('mappingProblem', () => {
  it('needs an email column', () => expect(mappingProblem(['full_name', null])).toMatch(/email/))
  it('allows several tag columns', () => expect(mappingProblem(['email', 'tags', 'tags'])).toBeNull())
  it('refuses a field used twice', () => expect(mappingProblem(['email', 'phone', 'phone'])).toBe('Only one column can be phone.'))
})

describe('formatting', () => {
  it('shows dates in UK time as DD/MM/YYYY', () => {
    // 23:30 UTC on 30 June is already 1 July in London (BST).
    expect(formatDate('2026-06-30T23:30:00Z')).toBe('01/07/2026')
    expect(formatDate('2026-12-31T23:30:00Z')).toBe('31/12/2026')
  })
  it('falls back to the email when there is no name', () => {
    expect(displayName({ firstName: null, lastName: null, email: 'a@b.com' })).toBe('a@b.com')
    expect(displayName({ firstName: 'Jo', lastName: null, email: 'a@b.com' })).toBe('Jo')
  })
  it('leaves empty values out of query strings', () => {
    expect(query({ q: 'jo bloggs', tag: '', page: 2, sort: undefined })).toBe('?q=jo+bloggs&page=2')
    expect(query({ q: '' })).toBe('')
  })
})
