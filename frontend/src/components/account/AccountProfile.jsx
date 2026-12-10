import { useEffect, useRef, useState } from 'react';
import axios from 'axios';
import useAccountProfile from '../../hooks/useAccountProfile.js';

const MAX_PHOTO_BYTES = 5 * 1024 * 1024;
const ALLOWED_MIME_TYPES = new Set(['image/jpeg', 'image/jpg', 'image/png', 'image/webp']);
const ALLOWED_EXTENSIONS = /\.(jpe?g|png|webp)$/i;
const PROGRAM_OPTIONS = ['BSA', 'BSIT', 'BSECE', 'BSIE', 'BSCpE', 'BSIS', 'BECEd', 'BSEntrep'];
const YEAR_OPTIONS = ['1st Year', '2nd Year', '3rd Year', '4th Year', 'Irregular'];

function getSectionPrefix(program, yearLevel) {
  if (yearLevel === 'Irregular') return 'IRREG';
  const year = (yearLevel || '').match(/^([1-4])/);
  return program && year ? `${program.trim().toUpperCase()}-${year[1]}` : '';
}

function getSectionLetter(section, prefix) {
  if (!section || !prefix || prefix === 'IRREG') return '';
  const value = section.trim().toUpperCase();
  const suffix = value.startsWith(prefix) ? value.slice(prefix.length) : value;
  return (suffix.match(/[A-Z]/) || [''])[0];
}

function formatSection(section, program, yearLevel) {
  const prefix = getSectionPrefix(program, yearLevel);
  if (!prefix) return (section || '').trim().toUpperCase();
  if (prefix === 'IRREG') return prefix;
  return prefix + getSectionLetter(section, prefix);
}

function getAntiForgeryToken() {
  const input = document.querySelector('#account-antiforgery-source input[name="__RequestVerificationToken"]')
    || document.querySelector('input[name="__RequestVerificationToken"]');
  return input ? input.value : '';
}

function initialsFor(profile) {
  if (profile?.isAdmin || profile?.role === 'ADMIN') return 'A';
  if (profile?.initials) return profile.initials.toUpperCase();
  const parts = (profile?.displayName || '').trim().split(/\s+/).filter(Boolean);
  return parts.length > 1
    ? `${parts[0][0]}${parts.at(-1)[0]}`.toUpperCase()
    : (parts[0]?.slice(0, 2).toUpperCase() || '?');
}

function evaluatePasswordStrength(password) {
  if (!password) return { score: 0, label: '', tone: '' };
  let score = 0;
  if (password.length >= 8) score += 1;
  if (password.length >= 12) score += 1;
  if (/[a-z]/.test(password) && /[A-Z]/.test(password)) score += 1;
  if (/\d/.test(password) && /[^A-Za-z0-9]/.test(password)) score += 1;
  else if (/\d/.test(password) || /[^A-Za-z0-9]/.test(password)) score += 0.5;

  const rounded = Math.min(4, Math.max(1, Math.round(score)));
  const map = {
    1: { label: 'Weak', tone: 'weak' },
    2: { label: 'Fair', tone: 'fair' },
    3: { label: 'Good', tone: 'good' },
    4: { label: 'Strong', tone: 'strong' }
  };
  return { score: rounded, ...map[rounded] };
}

function EyeIcon({ visible }) {
  if (visible) {
    return (
      <svg viewBox="0 0 24 24" aria-hidden="true">
        <path d="M17.94 17.94A10.07 10.07 0 0 1 12 20c-7 0-11-8-11-8a18.45 18.45 0 0 1 5.06-5.94" />
        <path d="M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 8 11 8a18.5 18.5 0 0 1-2.16 3.19" />
        <path d="m1 1 22 22" />
        <path d="M14.12 14.12a3 3 0 1 1-4.24-4.24" />
      </svg>
    );
  }
  return (
    <svg viewBox="0 0 24 24" aria-hidden="true">
      <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8Z" />
      <circle cx="12" cy="12" r="3" />
    </svg>
  );
}

function VerificationPill({ status }) {
  const normalized = (status || 'PENDING').toUpperCase();
  const isApproved = normalized === 'APPROVED';
  const isRejected = normalized === 'REJECTED';
  const toneClass = isApproved
    ? 'account-pill--emerald'
    : isRejected
      ? 'account-pill--rose'
      : 'account-pill--amber';

  return (
    <span className={`account-pill ${toneClass}`}>
      {isApproved && (
        <svg viewBox="0 0 20 20" aria-hidden="true">
          <path d="M16.704 5.29a1 1 0 0 1 .006 1.414l-7.25 7.3a1 1 0 0 1-1.42 0l-3.75-3.78a1 1 0 1 1 1.42-1.41l3.04 3.065 6.54-6.584a1 1 0 0 1 1.414-.005Z" fill="currentColor" stroke="none" />
        </svg>
      )}
      {normalized}
    </span>
  );
}

function StandingBanner({ profile }) {
  const warningCount = Number(profile?.activeWarningsCount || 0);
  const noShowCount = Number(profile?.confirmedNoShowsCount || 0);
  const warnings = Array.isArray(profile?.warnings) ? profile.warnings : [];
  const restriction = profile?.activeRestriction || null;

  if (warningCount <= 0 && !restriction) return null;

  const isCritical = Boolean(restriction);
  return (
    <section
      className={`account-warning-banner ${isCritical ? 'account-warning-banner--critical' : ''}`}
      role="alert"
      aria-live="polite"
    >
      <div className="account-warning-banner__head">
        <span className="account-warning-banner__title">
          <svg viewBox="0 0 24 24" aria-hidden="true">
            <path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10Z" />
            <line x1="12" y1="8" x2="12" y2="12" />
            <line x1="12" y1="16" x2="12.01" y2="16" />
          </svg>
          {restriction ? restriction.typeLabel : 'Account Warning Notice'}
        </span>
        <div className="account-warning-banner__badges">
          {warningCount > 0 && (
            <span className="account-pill account-pill--amber">
              {warningCount} {warningCount === 1 ? 'WARNING' : 'WARNINGS'}
            </span>
          )}
          {noShowCount > 0 && (
            <span className="account-pill account-pill--blue">
              STRIKE {noShowCount}/3
            </span>
          )}
          {restriction && (
            <span className="account-pill account-pill--rose">
              {restriction.isPermanentBan ? 'PERMANENT' : 'SUSPENDED'}
            </span>
          )}
        </div>
      </div>

      {restriction ? (
        <div className="account-warning-item">
          <div className="account-warning-item__meta">
            <span>{restriction.typeLabel}</span>
            {restriction.expiresAt && <span className="account-warning-item__time">Ends: {restriction.expiresAt}</span>}
          </div>
          <p className="account-warning-item__reason">{restriction.reason}</p>
        </div>
      ) : (
        <>
          <p className="account-warning-banner__desc">
            Your account has {warningCount === 1 ? 'an active administrator warning' : `${warningCount} active administrator warnings`}. Please follow campus rental and handover rules to avoid account suspension.
          </p>
          {warnings.length > 0 && (
            <ul className="account-warning-list">
              {warnings.slice(0, 3).map((item, idx) => (
                <li key={item.id || idx} className="account-warning-item">
                  <div className="account-warning-item__meta">
                    <span>{item.sourceLabel || 'Official Warning'}</span>
                    {item.createdAt && <span className="account-warning-item__time">{item.createdAt}</span>}
                  </div>
                  <p className="account-warning-item__reason">{item.reason}</p>
                </li>
              ))}
            </ul>
          )}
          <p className="account-warning-banner__policy">
            Policy: 1st No-Show = Warning · 2nd No-Show = 7-Day Suspension · 3rd No-Show = Permanent Ban.
          </p>
        </>
      )}
    </section>
  );
}

export default function AccountProfile({ root }) {
  const { profile, setProfile, loading, error, refresh } = useAccountProfile(root.dataset.profileUrl);

  const [activeTab, setActiveTab] = useState('profile');
  const [previewUrl, setPreviewUrl] = useState('');
  const [photoUploading, setPhotoUploading] = useState(false);
  const [photoFeedback, setPhotoFeedback] = useState(null);
  const fileInputRef = useRef(null);

  const [formState, setFormState] = useState({ program: '', yearLevel: '', section: '', phone: '' });
  const [profileSaving, setProfileSaving] = useState(false);
  const [profileFeedback, setProfileFeedback] = useState(null);

  const [pwForm, setPwForm] = useState({ currentPassword: '', newPassword: '', confirmNewPassword: '' });
  const [showPw, setShowPw] = useState({ current: false, next: false, confirm: false });
  const [pwSaving, setPwSaving] = useState(false);
  const [pwFeedback, setPwFeedback] = useState(null);
  const [pwErrors, setPwErrors] = useState({});

  useEffect(() => {
    const refreshOnOpen = () => {
      setPhotoFeedback(null);
      setProfileFeedback(null);
      setPwFeedback(null);
      refresh();
    };
    document.addEventListener('unishare:refresh-profile', refreshOnOpen);
    return () => document.removeEventListener('unishare:refresh-profile', refreshOnOpen);
  }, [refresh]);

  useEffect(() => {
    if (!profile) return;
    document.dispatchEvent(new CustomEvent('unishare:account-profile', { detail: profile }));
    setFormState({
      program: profile.program || '',
      yearLevel: profile.yearLevel || '',
      section: formatSection(profile.section || '', profile.program || '', profile.yearLevel || ''),
      phone: profile.phone || ''
    });
  }, [profile]);

  useEffect(() => () => {
    if (previewUrl) URL.revokeObjectURL(previewUrl);
  }, [previewUrl]);

  if (loading && !profile) {
    return (
      <div className="account-profile-loading" role="status">
        <span>Loading profile…</span>
      </div>
    );
  }
  if (error && !profile) {
    return <div className="account-profile-error" role="status">{error}</div>;
  }
  if (!profile) return null;

  const isAdmin = Boolean(profile.isAdmin || profile.role === 'ADMIN');
  const role = (profile.role || 'STUDENT').toUpperCase();
  const displayName = profile.displayName || 'Account';
  const activeAvatarUrl = previewUrl || profile.profilePhoto || '';
  const hasDirtyProfile = !isAdmin && (
    (formState.program || '') !== (profile.program || '') ||
    (formState.yearLevel || '') !== (profile.yearLevel || '') ||
    (formState.section || '') !== (profile.section || '') ||
    (formState.phone || '') !== (profile.phone || '')
  );

  function syncDomAvatars(nextUrl) {
    document.querySelectorAll('[data-user-avatar]').forEach((img) => {
      if (nextUrl) img.setAttribute('src', nextUrl);
    });
  }

  async function handlePhotoChange(event) {
    const file = event.target.files?.[0];
    event.target.value = '';
    if (!file) return;

    setPhotoFeedback(null);

    if (!ALLOWED_MIME_TYPES.has(file.type.toLowerCase()) && !ALLOWED_EXTENSIONS.test(file.name)) {
      setPhotoFeedback({ type: 'error', text: 'Please select a .jpg, .jpeg, .png, or .webp image.' });
      return;
    }

    if (file.size > MAX_PHOTO_BYTES) {
      setPhotoFeedback({ type: 'error', text: 'Image must be 5 MB or smaller.' });
      return;
    }

    const localUrl = URL.createObjectURL(file);
    if (previewUrl) URL.revokeObjectURL(previewUrl);
    setPreviewUrl(localUrl);
    setPhotoUploading(true);

    try {
      const formData = new FormData();
      formData.append('photo', file);
      formData.append('__RequestVerificationToken', getAntiForgeryToken());

      const response = await axios.post(root.dataset.uploadPhotoUrl, formData, {
        withCredentials: true,
        headers: { Accept: 'application/json' }
      });

      const nextPhotoUrl = response.data?.profilePhoto || '';
      const updated = { ...profile, profilePhoto: nextPhotoUrl };
      setProfile(updated);
      setPreviewUrl('');
      URL.revokeObjectURL(localUrl);
      syncDomAvatars(nextPhotoUrl);
      document.dispatchEvent(new CustomEvent('unishare:account-profile', { detail: updated }));
      setPhotoFeedback({ type: 'success', text: response.data?.message || 'Profile photo updated.' });
    } catch (uploadError) {
      setPreviewUrl('');
      URL.revokeObjectURL(localUrl);
      setPhotoFeedback({
        type: 'error',
        text: uploadError.response?.data?.message || 'Failed to upload profile photo. Please try again.'
      });
    } finally {
      setPhotoUploading(false);
    }
  }

  async function handleRemovePhoto() {
    if (photoUploading || !activeAvatarUrl) return;
    setPhotoFeedback(null);
    setPhotoUploading(true);

    try {
      const body = new URLSearchParams();
      body.append('__RequestVerificationToken', getAntiForgeryToken());

      const response = await axios.post(root.dataset.removePhotoUrl, body, {
        withCredentials: true,
        headers: { Accept: 'application/json' }
      });

      const updated = { ...profile, profilePhoto: null };
      setProfile(updated);
      setPreviewUrl('');
      document.dispatchEvent(new CustomEvent('unishare:account-profile', { detail: updated }));
      setPhotoFeedback({ type: 'success', text: response.data?.message || 'Profile photo removed.' });
    } catch (removeError) {
      setPhotoFeedback({
        type: 'error',
        text: removeError.response?.data?.message || 'Could not remove profile photo.'
      });
    } finally {
      setPhotoUploading(false);
    }
  }

  async function handleSaveProfile(event) {
    event.preventDefault();
    if (profileSaving || !hasDirtyProfile) return;
    setProfileFeedback(null);

    if (formState.phone && !/^\d{11}$/.test(formState.phone.trim())) {
      setProfileFeedback({ type: 'error', text: 'Contact number must be exactly 11 digits.' });
      return;
    }
    if (!formState.program || !formState.yearLevel) {
      setProfileFeedback({ type: 'error', text: 'Choose your course and year level.' });
      return;
    }
    const sectionPrefix = getSectionPrefix(formState.program, formState.yearLevel);
    if (sectionPrefix !== 'IRREG' && !getSectionLetter(formState.section, sectionPrefix)) {
      setProfileFeedback({ type: 'error', text: 'Add your section letter, for example BSIT-4A.' });
      return;
    }

    setProfileSaving(true);
    try {
      const body = new URLSearchParams();
      body.append('__RequestVerificationToken', getAntiForgeryToken());
      body.append('Program', formState.program.trim());
      body.append('YearLevel', formState.yearLevel.trim());
      body.append('Section', formState.section.trim());
      body.append('Phone', formState.phone.trim());

      const response = await axios.post(root.dataset.updateProfileUrl, body, {
        withCredentials: true,
        headers: { Accept: 'application/json' }
      });

      const updated = {
        ...profile,
        program: response.data?.program ?? formState.program.trim(),
        yearLevel: response.data?.yearLevel ?? formState.yearLevel.trim(),
        section: response.data?.section ?? formState.section.trim(),
        phone: response.data?.phone ?? formState.phone.trim()
      };
      setProfile(updated);
      document.dispatchEvent(new CustomEvent('unishare:account-profile', { detail: updated }));
      setProfileFeedback({ type: 'success', text: response.data?.message || 'Profile details updated.' });
    } catch (saveError) {
      setProfileFeedback({
        type: 'error',
        text: saveError.response?.data?.message || 'Could not save profile changes.'
      });
    } finally {
      setProfileSaving(false);
    }
  }

  async function handlePasswordSubmit(event) {
    event.preventDefault();
    if (pwSaving) return;

    const nextErrors = {};
    if (!pwForm.currentPassword) nextErrors.currentPassword = 'Enter your current password.';
    if (!pwForm.newPassword || pwForm.newPassword.length < 8) {
      nextErrors.newPassword = 'New password must be at least 8 characters.';
    }
    if (pwForm.confirmNewPassword !== pwForm.newPassword) {
      nextErrors.confirmNewPassword = 'Passwords do not match.';
    }

    setPwErrors(nextErrors);
    setPwFeedback(null);
    if (Object.keys(nextErrors).length > 0) return;

    setPwSaving(true);
    try {
      const body = new URLSearchParams();
      body.append('__RequestVerificationToken', getAntiForgeryToken());
      body.append('CurrentPassword', pwForm.currentPassword);
      body.append('NewPassword', pwForm.newPassword);
      body.append('ConfirmNewPassword', pwForm.confirmNewPassword);

      const response = await axios.post(root.dataset.changePasswordUrl, body, {
        withCredentials: true,
        headers: {
          Accept: 'application/json',
          'X-Requested-With': 'XMLHttpRequest'
        }
      });

      setPwForm({ currentPassword: '', newPassword: '', confirmNewPassword: '' });
      setPwErrors({});
      setPwFeedback({ type: 'success', text: response.data?.message || 'Password updated successfully.' });
    } catch (pwError) {
      const serverErrors = pwError.response?.data?.errors || {};
      setPwErrors({
        currentPassword: serverErrors.CurrentPassword || '',
        newPassword: serverErrors.NewPassword || '',
        confirmNewPassword: serverErrors.ConfirmNewPassword || ''
      });
      setPwFeedback({
        type: 'error',
        text: pwError.response?.data?.message || 'Failed to update password. Please try again.'
      });
    } finally {
      setPwSaving(false);
    }
  }

  const strength = evaluatePasswordStrength(pwForm.newPassword);

  return (
    <div className="account-modal-shell">
      <div className="account-tabs" role="tablist" aria-label="Account sections">
        <button
          type="button"
          role="tab"
          aria-selected={activeTab === 'profile'}
          className={`account-tab ${activeTab === 'profile' ? 'is-active' : ''}`}
          onClick={() => setActiveTab('profile')}
        >
          Profile Details
        </button>
        <button
          type="button"
          role="tab"
          aria-selected={activeTab === 'security'}
          className={`account-tab ${activeTab === 'security' ? 'is-active' : ''}`}
          onClick={() => setActiveTab('security')}
        >
          Security &amp; Password
        </button>
      </div>

      <div className="account-modal-scroll">
        {activeTab === 'profile' ? (
          <div role="tabpanel" className="account-tab-panel">
            {!isAdmin && <StandingBanner profile={profile} />}
            <div className="account-profile-summary">
              <div className="account-avatar-wrap">
                <div className="account-avatar account-avatar--large">
                  {activeAvatarUrl
                    ? <img className="account-avatar__img" src={activeAvatarUrl} alt={displayName} />
                    : <span>{initialsFor(profile)}</span>}
                  {photoUploading && (
                    <span className="account-avatar__spinner" aria-label="Uploading photo">
                      <span className="account-spinner-ring" />
                    </span>
                  )}
                </div>
                <button
                  type="button"
                  className="account-avatar-cam-btn"
                  aria-label={activeAvatarUrl ? 'Change profile photo' : 'Upload profile photo'}
                  title={activeAvatarUrl ? 'Change photo' : 'Upload photo'}
                  disabled={photoUploading}
                  onClick={() => fileInputRef.current?.click()}
                >
                  <svg viewBox="0 0 24 24" aria-hidden="true">
                    <path d="M23 19a2 2 0 0 1-2 2H3a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h4l2-3h6l2 3h4a2 2 0 0 1 2 2z" />
                    <circle cx="12" cy="13" r="4" />
                  </svg>
                </button>
                <input
                  ref={fileInputRef}
                  type="file"
                  className="account-file-input-hidden"
                  style={{ display: 'none' }}
                  accept=".jpg,.jpeg,.png,.webp,image/jpeg,image/png,image/webp"
                  hidden
                  onChange={handlePhotoChange}
                />
              </div>

              <div className="account-profile-identity">
                <h3>{displayName}</h3>
                <p>{isAdmin ? 'UniShare Administrator' : 'QCU Student · Peer Rental Member'}</p>
                <div className="account-photo-actions">
                  <button
                    type="button"
                    className="account-photo-btn account-photo-btn--primary"
                    disabled={photoUploading}
                    onClick={() => fileInputRef.current?.click()}
                  >
                    {photoUploading ? 'Uploading…' : activeAvatarUrl ? 'Change Photo' : 'Upload Photo'}
                  </button>
                  {activeAvatarUrl && (
                    <button
                      type="button"
                      className="account-photo-btn account-photo-btn--ghost"
                      disabled={photoUploading}
                      onClick={handleRemovePhoto}
                    >
                      Remove
                    </button>
                  )}
                </div>
              </div>
            </div>

            {photoFeedback && (
              <div className={`account-feedback account-feedback--${photoFeedback.type}`} role="status">
                {photoFeedback.text}
              </div>
            )}
            {error && <p className="account-profile-notice" role="status">{error}</p>}

            {isAdmin ? (
              <>
                <dl className="account-profile-grid">
                  <div className="account-profile-field">
                    <dt>Username</dt>
                    <dd className={!profile.username ? 'is-empty' : ''}>{profile.username || 'Not available'}</dd>
                  </div>
                  <div className="account-profile-field">
                    <dt>Email address</dt>
                    <dd className={!profile.email ? 'is-empty' : ''}>{profile.email || 'Not available'}</dd>
                  </div>
                  <div className="account-profile-field">
                    <dt>Contact number</dt>
                    <dd className={!profile.contactNumber ? 'is-empty' : ''}>{profile.contactNumber || 'Not available'}</dd>
                  </div>
                  <div className="account-profile-field">
                    <dt>Admin since</dt>
                    <dd className={!profile.registered ? 'is-empty' : ''}>{profile.registered || 'Not available'}</dd>
                  </div>
                </dl>
                <div className="account-status-row account-status-row--admin">
                  <div className="account-profile-field">
                    <dt>Role</dt>
                    <dd><span className="account-pill account-pill--blue">{role}</span></dd>
                  </div>
                </div>
              </>
            ) : (
              <form onSubmit={handleSaveProfile} noValidate>
                <div className="account-profile-grid">
                  <div className="account-profile-field">
                    <dt>Student ID</dt>
                    <dd className={!profile.studentId ? 'is-empty' : ''}>{profile.studentId || 'Not available'}</dd>
                  </div>
                  <div className="account-profile-field">
                    <dt>Email address</dt>
                    <dd className={!profile.email ? 'is-empty' : ''}>{profile.email || 'Not available'}</dd>
                  </div>

                  <label className="account-profile-field account-profile-field--editable" htmlFor="account-program">
                    <span className="account-field-label">Course / program</span>
                    <select
                      id="account-program"
                      required
                      value={formState.program}
                      onChange={(e) => setFormState((prev) => {
                        const program = e.target.value;
                        return { ...prev, program, section: formatSection(prev.section, program, prev.yearLevel) };
                      })}
                    >
                      <option value="">Choose course</option>
                      {formState.program && !PROGRAM_OPTIONS.includes(formState.program) && <option value={formState.program}>{formState.program}</option>}
                      {PROGRAM_OPTIONS.map((program) => <option key={program} value={program}>{program}</option>)}
                    </select>
                  </label>

                  <label className="account-profile-field account-profile-field--editable" htmlFor="account-year-level">
                    <span className="account-field-label">Year level</span>
                    <select
                      id="account-year-level"
                      required
                      value={formState.yearLevel}
                      onChange={(e) => setFormState((prev) => {
                        const yearLevel = e.target.value;
                        return { ...prev, yearLevel, section: formatSection(prev.section, prev.program, yearLevel) };
                      })}
                    >
                      <option value="">Choose year level</option>
                      {formState.yearLevel && !YEAR_OPTIONS.includes(formState.yearLevel) && <option value={formState.yearLevel}>{formState.yearLevel}</option>}
                      {YEAR_OPTIONS.map((year) => <option key={year} value={year}>{year}</option>)}
                    </select>
                  </label>

                  <label className="account-profile-field account-profile-field--editable" htmlFor="account-section">
                    <span className="account-field-label">Section</span>
                    <input
                      id="account-section"
                      type="text"
                      maxLength={getSectionPrefix(formState.program, formState.yearLevel).length + 1 || 40}
                      placeholder={getSectionPrefix(formState.program, formState.yearLevel) || 'Choose course and year first'}
                      disabled={!getSectionPrefix(formState.program, formState.yearLevel) || formState.yearLevel === 'Irregular'}
                      aria-describedby="account-section-hint"
                      value={formState.section}
                      onChange={(e) => setFormState((prev) => {
                        const prefix = getSectionPrefix(prev.program, prev.yearLevel);
                        if (!prefix || prefix === 'IRREG') return prev;
                        return { ...prev, section: formatSection(e.target.value, prev.program, prev.yearLevel) };
                      })}
                      onKeyDown={(e) => {
                        const prefix = getSectionPrefix(formState.program, formState.yearLevel);
                        if (!prefix || prefix === 'IRREG') return;
                        const start = e.currentTarget.selectionStart || 0;
                        const end = e.currentTarget.selectionEnd || 0;
                        if ((e.key === 'Backspace' && start <= prefix.length && end <= prefix.length)
                          || (e.key === 'Delete' && start < prefix.length && start === end)) e.preventDefault();
                      }}
                      onFocus={(e) => {
                        const prefix = getSectionPrefix(formState.program, formState.yearLevel);
                        if (prefix && prefix !== 'IRREG' && e.currentTarget.selectionStart < prefix.length) {
                          const input = e.currentTarget;
                          window.setTimeout(() => input.setSelectionRange(input.value.length, input.value.length), 0);
                        }
                      }}
                    />
                    <span className="account-profile-field__hint" id="account-section-hint">{formState.yearLevel === 'Irregular' ? 'Irregular students use IRREG.' : 'Add your section letter, for example BSIT-4A.'}</span>
                  </label>

                  <label className="account-profile-field account-profile-field--editable" htmlFor="account-phone">
                    <span className="account-field-label">Contact</span>
                    <input
                      id="account-phone"
                      type="tel"
                      maxLength={11}
                      placeholder="Not available"
                      value={formState.phone}
                      onChange={(e) => setFormState((prev) => ({ ...prev, phone: e.target.value }))}
                    />
                  </label>
                </div>

                <dl className="account-status-row account-status-row--four">
                  <div className="account-profile-field">
                    <dt>Verification status</dt>
                    <dd><VerificationPill status={profile.verificationStatus} /></dd>
                  </div>
                  <div className="account-profile-field">
                    <dt>Account standing</dt>
                    <dd>
                      {Number(profile.activeWarningsCount || 0) > 0 ? (
                        <span className="account-pill account-pill--amber">
                          {profile.activeWarningsCount} {Number(profile.activeWarningsCount) === 1 ? 'WARNING' : 'WARNINGS'}
                        </span>
                      ) : (
                        <span className="account-pill account-pill--emerald">GOOD STANDING</span>
                      )}
                    </dd>
                  </div>
                  <div className="account-profile-field">
                    <dt>Role</dt>
                    <dd><span className="account-pill account-pill--blue">{role}</span></dd>
                  </div>
                  <div className="account-profile-field">
                    <dt>Member since</dt>
                    <dd className={!profile.registered ? 'is-empty' : ''}>{profile.registered || 'Not available'}</dd>
                  </div>
                </dl>

                {profileFeedback && (
                  <div className={`account-feedback account-feedback--${profileFeedback.type}`} role="status">
                    {profileFeedback.text}
                  </div>
                )}

                <div className="account-profile-save-row">
                  <button
                    type="submit"
                    className="account-primary-btn"
                    disabled={!hasDirtyProfile || profileSaving}
                  >
                    {profileSaving ? 'Saving…' : 'Save Profile Changes'}
                  </button>
                </div>
              </form>
            )}
          </div>
        ) : (
          <section role="tabpanel" className="account-password-panel" aria-labelledby="account-password-title">
            <div className="account-password-panel__heading">
              <span className="account-password-panel__icon" aria-hidden="true">
                <svg viewBox="0 0 24 24" aria-hidden="true">
                  <rect x="3" y="11" width="18" height="11" rx="2" ry="2" />
                  <path d="M7 11V7a5 5 0 0 1 10 0v4" />
                </svg>
              </span>
              <div>
                <h3 id="account-password-title">Change password</h3>
                <p>Keep your account secure by using a strong password.</p>
              </div>
            </div>

            {pwFeedback && (
              <div className={`account-feedback account-feedback--${pwFeedback.type}`} role="status" aria-live="polite">
                {pwFeedback.text}
              </div>
            )}

            <form className="account-password-form" onSubmit={handlePasswordSubmit} noValidate>
              <div className={`account-password-field ${pwErrors.currentPassword ? 'has-error' : ''}`}>
                <label htmlFor="account-current-password">Current password</label>
                <div className="account-input-wrap">
                  <input
                    id="account-current-password"
                    name="CurrentPassword"
                    type={showPw.current ? 'text' : 'password'}
                    autoComplete="current-password"
                    value={pwForm.currentPassword}
                    onChange={(e) => {
                      setPwForm((prev) => ({ ...prev, currentPassword: e.target.value }));
                      setPwErrors((prev) => ({ ...prev, currentPassword: '' }));
                    }}
                    required
                  />
                  <button
                    type="button"
                    className="account-eye-btn"
                    aria-label={showPw.current ? 'Hide current password' : 'Show current password'}
                    onClick={() => setShowPw((prev) => ({ ...prev, current: !prev.current }))}
                  >
                    <EyeIcon visible={showPw.current} />
                  </button>
                </div>
                {pwErrors.currentPassword && <span className="account-field-error">{pwErrors.currentPassword}</span>}
              </div>

              <div className="account-password-fields-row">
                <div className={`account-password-field ${pwErrors.newPassword ? 'has-error' : ''}`}>
                  <label htmlFor="account-new-password">New password</label>
                  <div className="account-input-wrap">
                    <input
                      id="account-new-password"
                      name="NewPassword"
                      type={showPw.next ? 'text' : 'password'}
                      autoComplete="new-password"
                      minLength={8}
                      maxLength={100}
                      value={pwForm.newPassword}
                      onChange={(e) => {
                        setPwForm((prev) => ({ ...prev, newPassword: e.target.value }));
                        setPwErrors((prev) => ({ ...prev, newPassword: '' }));
                      }}
                      required
                    />
                    <button
                      type="button"
                      className="account-eye-btn"
                      aria-label={showPw.next ? 'Hide new password' : 'Show new password'}
                      onClick={() => setShowPw((prev) => ({ ...prev, next: !prev.next }))}
                    >
                      <EyeIcon visible={showPw.next} />
                    </button>
                  </div>
                  {pwErrors.newPassword && <span className="account-field-error">{pwErrors.newPassword}</span>}
                </div>

                <div className={`account-password-field ${pwErrors.confirmNewPassword ? 'has-error' : ''}`}>
                  <label htmlFor="account-confirm-password">Confirm new password</label>
                  <div className="account-input-wrap">
                    <input
                      id="account-confirm-password"
                      name="ConfirmNewPassword"
                      type={showPw.confirm ? 'text' : 'password'}
                      autoComplete="new-password"
                      minLength={8}
                      maxLength={100}
                      value={pwForm.confirmNewPassword}
                      onChange={(e) => {
                        setPwForm((prev) => ({ ...prev, confirmNewPassword: e.target.value }));
                        setPwErrors((prev) => ({ ...prev, confirmNewPassword: '' }));
                      }}
                      required
                    />
                    <button
                      type="button"
                      className="account-eye-btn"
                      aria-label={showPw.confirm ? 'Hide confirm password' : 'Show confirm password'}
                      onClick={() => setShowPw((prev) => ({ ...prev, confirm: !prev.confirm }))}
                    >
                      <EyeIcon visible={showPw.confirm} />
                    </button>
                  </div>
                  {pwErrors.confirmNewPassword && <span className="account-field-error">{pwErrors.confirmNewPassword}</span>}
                </div>
              </div>

              {pwForm.newPassword && (
                <div className="account-strength" aria-live="polite">
                  <div className="account-strength-bars">
                    {[1, 2, 3, 4].map((step) => (
                      <span
                        key={step}
                        className={`account-strength-bar ${step <= strength.score ? `is-${strength.tone}` : ''}`}
                      />
                    ))}
                  </div>
                  <span className={`account-strength-label is-${strength.tone}`}>
                    Password strength: {strength.label}
                  </span>
                </div>
              )}

              <div className="account-password-actions">
                <span className="account-password-security">
                  <svg viewBox="0 0 24 24" aria-hidden="true">
                    <path d="M12 22s8-4 8-11V5l-8-3-8 3v6c0 7 8 11 8 11Z" />
                    <path d="m9 12 2 2 4-4" />
                  </svg>
                  Your information is protected.
                </span>

                <button className="account-password-submit" type="submit" disabled={pwSaving}>
                  {pwSaving ? 'Updating…' : 'Update password'}
                </button>
              </div>
            </form>
          </section>
        )}
      </div>
    </div>
  );
}
