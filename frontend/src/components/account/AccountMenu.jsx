import { useEffect, useRef, useState } from 'react';

function initialsFor(profile, role) {
  if (role === 'ADMIN' || profile?.isAdmin) return 'A';
  if (profile?.initials) return profile.initials.toUpperCase();
  const parts = (profile?.displayName || '').trim().split(/\s+/).filter(Boolean);
  return parts.length > 1 ? `${parts[0][0]}${parts.at(-1)[0]}`.toUpperCase() : (parts[0]?.slice(0, 2).toUpperCase() || '?');
}

export default function AccountMenu({ root }) {
  const [profile, setProfile] = useState(null);
  const [open, setOpen] = useState(false);
  const toggleRef = useRef(null);
  const profileUrl = root.dataset.profileUrl;
  const publicProfileUrl = root.dataset.publicProfileUrl;
  const role = (root.dataset.role || 'STUDENT').toUpperCase();
  const name = profile?.displayName || 'Account';
  const subtitle = role === 'ADMIN' ? 'Administrator' : profile?.verificationStatus === 'APPROVED' ? 'Verified Student' : 'Pending Verification';
  const showVerification = root.dataset.showVerification !== 'false';
  const showAdminVerification = root.dataset.showAdminVerification !== 'false';

  useEffect(() => {
    function updateProfile(event) { setProfile(event.detail || null); }
    document.addEventListener('unishare:account-profile', updateProfile);
    return () => document.removeEventListener('unishare:account-profile', updateProfile);
  }, []);

  useEffect(() => {
    const modal = document.querySelector('[data-account-modal]');
    const dialog = modal?.querySelector('[data-account-dialog]');
    function closeModal() {
      if (!modal || modal.hidden) return;
      modal.hidden = true;
      modal.setAttribute('aria-hidden', 'true');
      document.body.classList.remove('account-modal-open');
      toggleRef.current?.focus();
    }
    function onDocumentClick(event) {
      if (!root.contains(event.target)) setOpen(false);
      if (event.target.closest?.('[data-account-close]')) closeModal();
    }
    function onKeyDown(event) {
      if (event.key === 'Escape') {
        if (modal && !modal.hidden) closeModal();
        else if (open) { setOpen(false); toggleRef.current?.focus(); }
      }
      if (event.key !== 'Tab' || !modal || modal.hidden || !dialog) return;
      const items = dialog.querySelectorAll('button:not([disabled]), a[href], input:not([disabled]), [tabindex]:not([tabindex="-1"])');
      const first = items[0], last = items[items.length - 1];
      if (!first) { event.preventDefault(); dialog.focus(); }
      else if (event.shiftKey && (document.activeElement === first || document.activeElement === dialog)) { event.preventDefault(); last.focus(); }
      else if (!event.shiftKey && document.activeElement === last) { event.preventDefault(); first.focus(); }
    }
    document.addEventListener('click', onDocumentClick);
    document.addEventListener('keydown', onKeyDown);
    return () => {
      document.removeEventListener('click', onDocumentClick);
      document.removeEventListener('keydown', onKeyDown);
    };
  }, [open, root]);

  function showProfile() {
    setOpen(false);
    const modal = document.querySelector('[data-account-modal]');
    const dialog = modal?.querySelector('[data-account-dialog]');
    if (!modal) return;
    modal.hidden = false;
    modal.setAttribute('aria-hidden', 'false');
    document.body.classList.add('account-modal-open');
    dialog?.focus();
    document.dispatchEvent(new CustomEvent('unishare:refresh-profile'));
  }

  const hasLogoutForm = Boolean(root.dataset.logoutForm && document.getElementById(root.dataset.logoutForm));
  async function confirmLogout(event) {
    if (root.dataset.confirmLogout !== 'true') {
      return;
    }
    event.preventDefault();
    const logoutForm = root.dataset.logoutForm ? document.getElementById(root.dataset.logoutForm) : null;
    if (!logoutForm) {
      return;
    }
    const ui = window.UniShareUI;
    const confirmed = ui && typeof ui.confirm === 'function'
      ? await ui.confirm({
          title: 'Log Out',
          message: 'Are you sure you want to log out of UniShare?',
          confirmText: 'Log Out',
          cancelText: 'Stay Signed In',
          variant: 'danger'
        })
      : false;
    if (confirmed) {
      HTMLFormElement.prototype.submit.call(logoutForm);
    }
  }

  return <>
    <button className={`account-button ${root.dataset.accountButtonClass || ''}`.trim()} type="button" aria-haspopup="true" aria-expanded={open} aria-controls="account-dropdown" ref={toggleRef} onClick={() => setOpen((value) => !value)}>
      <span className="account-avatar" aria-hidden="true">
        {profile?.profilePhoto
          ? <img className="account-avatar__img" src={profile.profilePhoto} alt="" />
          : initialsFor(profile, role)}
      </span>
      <span className="account-copy"><span className="account-copy__top">{name}</span><span className="account-copy__bottom">{subtitle}</span></span>
      <svg className="account-chevron" viewBox="0 0 16 16" aria-hidden="true"><path d="m4 6 4 4 4-4" /></svg>
    </button>
    <div className="account-dropdown" id="account-dropdown" role="menu" hidden={!open}>
      <button className="account-dropdown__item" type="button" role="menuitem" onClick={showProfile}>
        <svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="8" r="3.5" /><path d="M5 20c.5-3.3 3.1-5 7-5s6.5 1.7 7 5" /></svg>My Account
      </button>
      {publicProfileUrl && <a className="account-dropdown__item" role="menuitem" href={publicProfileUrl}>
        <svg viewBox="0 0 24 24" aria-hidden="true"><rect x="3" y="4" width="18" height="16" rx="2.5" /><circle cx="9" cy="10" r="2" /><path d="M5.5 16.5c.6-2 2.1-3 3.5-3s2.9 1 3.5 3M15 9h3.5M15 13h3.5" /></svg>View Profile
      </a>}
      {showVerification && <a className="account-dropdown__item" role="menuitem" href={root.dataset.verificationUrl}>
        <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 2 3 6.5v2L12 13l9-4.5v-2L12 2Zm-7 9v5l7 3.5 7-3.5v-5l-7 3.5L5 11Z" /></svg>Verification Status
      </a>}
      {role === 'ADMIN' && showAdminVerification && <a className="account-dropdown__item" role="menuitem" href={root.dataset.adminUrl}>
        <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M9 11l3 3L22 4M21 12v7a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h11" /></svg>Admin Verification
      </a>}
      {hasLogoutForm && <div className="account-logout-form"><button className="account-dropdown__item account-dropdown__item--danger" type="submit" form={root.dataset.logoutForm} onClick={confirmLogout} role="menuitem">
        <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M10 17l5-5-5-5M15 12H3" /><path d="M12 3h6a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2h-6" /></svg>Logout
      </button></div>}
    </div>
  </>;
}
