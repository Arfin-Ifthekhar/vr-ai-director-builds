import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { loginNetwork } from '../src/index';

// One IPv6 /64 gives an attacker unlimited addresses, so login attempts are counted per /64.
describe('login rate-limit network', () => {
  it('keeps IPv4 addresses as they are', () => assert.equal(loginNetwork('203.0.113.7'), '203.0.113.7'));
  it('groups every address in one IPv6 /64', () => {
    assert.equal(loginNetwork('2001:db8:1:2:aaaa::1'), '2001:db8:1:2::/64');
    assert.equal(loginNetwork('2001:0db8:0001:0002:ffff:ffff:ffff:ffff'), '2001:db8:1:2::/64');
    assert.equal(loginNetwork('2001:db8::1'), '2001:db8:0:0::/64');
  });
});
