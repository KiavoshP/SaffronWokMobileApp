import React, { useState } from 'react';
import PhoneInput, { isPossiblePhoneNumber } from 'react-phone-number-input';
import flags from 'react-phone-number-input/flags';
import 'react-phone-number-input/style.css';
import { OrderHistory } from './CustomerViews';

async function accountRequest(path, body, token) {
  const response = await fetch('/api/' + path, {
    method: 'POST',
    headers: {
      ...(body && { 'Content-Type': 'application/json' }),
      ...(token && { Authorization: 'Bearer ' + token }),
    },
    body: body && JSON.stringify(body),
  });
  if (!response.ok) {
    const detail = await response.json().catch(() => null);
    throw new Error(typeof detail === 'string' ? detail : ({
      401: 'Check your phone number and password.',
      429: 'Too many attempts. Please try again later.',
      503: 'Phone verification is temporarily unavailable.',
    })[response.status] || 'The request could not be completed. Please try again.');
  }
  return response.status === 204 ? null : response.json();
}

export default function Account({ session, setSession, cart, setCart }) {
  const [step, setStep] = useState('sign-in');
  const [section, setSection] = useState('orders');
  const [notice, setNotice] = useState('');
  const [phone, setPhone] = useState();
  const [name, setName] = useState('');
  const [email, setEmail] = useState('');
  const [challenge, setChallenge] = useState(null);
  const [receipt, setReceipt] = useState(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');

  function begin(next) {
    setStep(next);
    setSection('orders');
    setChallenge(null);
    setReceipt(null);
    setError('');
  }

  async function run(action) {
    setBusy(true);
    setError('');
    setNotice('');
    try {
      await action();
    } catch (failure) {
      setError(failure.message);
    } finally {
      setBusy(false);
    }
  }

  function submit(event) {
    event.preventDefault();
    const fields = new FormData(event.currentTarget);
    const phoneNumber = phone;
    run(async () => {
      if ((step === 'sign-in' || step === 'phone') && !isPossiblePhoneNumber(phoneNumber || ''))
        throw new Error('Enter a valid phone number for the selected country.');
      if (step === 'sign-in') {
        setSession(await accountRequest('customer/login', { phoneNumber, password: fields.get('password') }));
      } else if (step === 'phone') {
        if (!name.trim()) throw new Error('Enter your full name.');
        const result = await accountRequest('phone-verification/request', { phoneNumber });
        setChallenge(result.challengeId);
        setStep('verify');
      } else if (step === 'verify') {
        const result = await accountRequest('phone-verification/confirm', { challengeId: challenge, code: fields.get('code') });
        setReceipt(result.token);
        setStep('register');
      } else {
        const password = fields.get('password');
        if (new TextEncoder().encode(password).length > 72)
          throw new Error('Use a password of at most 72 bytes.');
        setSession(await accountRequest('customer/register', {
          fullName: name.trim(), email: email.trim(), password, verificationReceipt: receipt,
        }));
        begin('sign-in');
      }
    });
  }

  function saveSettings(event, action) {
    event.preventDefault();
    const form = event.currentTarget;
    const fields = new FormData(form);
    if (action === 'delete' && !window.confirm(
      'Delete your SaffronWok account? This cannot be undone. SaffPOS order and points records are kept.'
    )) return;

    run(async () => {
      const currentPassword = fields.get('currentPassword');
      if (action === 'name') {
        const fullName = fields.get('fullName').trim();
        if (!fullName) throw new Error('Enter your full name.');
        const profile = await accountRequest('customer/settings/name', { fullName }, session.token);
        setSession({ ...session, profile });
        setNotice('Name updated.');
        return;
      }

      if (action === 'password') {
        const newPassword = fields.get('newPassword');
        if (newPassword !== fields.get('confirmPassword'))
          throw new Error('The new passwords do not match.');
        if (new TextEncoder().encode(newPassword).length > 72)
          throw new Error('Use a new password of at most 72 UTF-8 bytes.');

        await accountRequest('customer/settings/password', { currentPassword, newPassword }, session.token);
      } else {
        await accountRequest('customer/settings/delete', { currentPassword }, session.token);
        setPhone(undefined);
        setName('');
        setEmail('');
      }
      form.reset();
      setSession(null);
      begin('sign-in');
      setNotice(action === 'password' ? 'Password changed. Sign in with your new password.' : 'Account deleted.');
    });
  }

  if (session) return <section className="surface message account">
    <h1>{session.profile.fullName}</h1>
    <p>{session.profile.phoneNumber}</p>
    <nav className="filters account-sections" aria-label="Account sections">
      <button aria-pressed={section === 'orders'} onClick={() => { setSection('orders'); setError(''); setNotice(''); }}>Last Orders</button>
      <button aria-pressed={section === 'settings'} onClick={() => { setSection('settings'); setError(''); setNotice(''); }}>Settings</button>
    </nav>
    {section === 'orders' ? <OrderHistory key={session.token} token={session.token} cart={cart} setCart={setCart} />
      : <section className="account-settings">
        <h2>Settings</h2>
        {error && <p role="alert">{error}</p>}
        {notice && <p role="status">{notice}</p>}
        <form onSubmit={(event) => saveSettings(event, 'name')}>
          <fieldset disabled={busy}>
            <label>Full name <input name="fullName" defaultValue={session.profile.fullName}
              autoComplete="name" required maxLength={100} /></label>
            <button type="submit">Save name</button>
          </fieldset>
        </form>
        <form onSubmit={(event) => saveSettings(event, 'password')}>
          <fieldset disabled={busy}>
            <h3>Change password</h3>
            <label>Current password <input name="currentPassword" type="password" autoComplete="current-password" required /></label>
            <label>New password <input name="newPassword" type="password" autoComplete="new-password" minLength={6} required /></label>
            <label>Confirm new password <input name="confirmPassword" type="password" autoComplete="new-password" required /></label>
            <button type="submit">Change password</button>
          </fieldset>
        </form>
        <form onSubmit={(event) => saveSettings(event, 'delete')}>
          <fieldset disabled={busy}>
            <h3>Delete account</h3>
            <p>Deletes your SaffronWok sign-in. SaffPOS keeps its order and points records.</p>
            <label>Password to confirm deletion <input name="currentPassword" type="password" autoComplete="current-password" required /></label>
            <button type="submit">Delete account</button>
          </fieldset>
        </form>
        <button disabled={busy} onClick={() => run(async () => {
          await accountRequest('customer/logout', undefined, session.token);
          setSession(null);
          begin('sign-in');
        })}>Sign out</button>
      </section>}
  </section>;

  const signingIn = step === 'sign-in';
  return <section className="surface message account">
    <h1>{signingIn ? 'Customer Sign In' : 'Create an Account'}</h1>
    {notice && <p role="status">{notice}</p>}
    <form key={step} onSubmit={submit}>
      <fieldset disabled={busy}>
        {step === 'phone' && <>
          <label>Full name
            <input name="name" autoComplete="name" maxLength={100} required value={name}
              onChange={(event) => setName(event.target.value)} />
          </label>
          <label>Email
            <input name="email" type="email" autoComplete="email" maxLength={254} required value={email}
              onChange={(event) => setEmail(event.target.value)} />
          </label>
        </>}
        {(signingIn || step === 'phone') && <div className="account-phone">
          <label htmlFor="account-phone">Phone number</label>
          <PhoneInput id="account-phone" name="phone" flags={flags} defaultCountry="US" international
            countryCallingCodeEditable={false} autoComplete="tel" required value={phone} onChange={setPhone} />
        </div>}
        {step === 'verify' && <label>Six-digit verification code
          <input name="code" autoComplete="one-time-code" inputMode="numeric" pattern="[0-9]{6}" maxLength={6} required />
        </label>}
        {step === 'register' && <p>{name} · {email}</p>}
        {(signingIn || step === 'register') && <label>Password
          <input name="password" type="password" autoComplete={signingIn ? 'current-password' : 'new-password'}
            minLength={signingIn ? undefined : 6} required />
        </label>}
        {error && <p role="alert">{error}</p>}
        <button className="account-submit" type="submit">{busy ? 'Please wait…' : ({
          'sign-in': 'Sign in', phone: 'Text me a code', verify: 'Verify code', register: 'Create account',
        })[step]}</button>
        {step === 'verify' && <button type="button" onClick={() => begin('phone')}>Change number or resend code</button>}
        <button type="button" onClick={() => begin(signingIn ? 'phone' : 'sign-in')}>
          {signingIn ? 'Create an account' : 'Back to sign in'}
        </button>
      </fieldset>
    </form>
  </section>;
}
