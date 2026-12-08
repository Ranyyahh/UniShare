import '@vitejs/plugin-react/preamble';
import { createRoot } from 'react-dom/client';
import AccountProfile from './components/account/AccountProfile.jsx';
import AccountMenu from './components/account/AccountMenu.jsx';
import './styles.css';

document.querySelectorAll('[data-react-account-profile]').forEach((element) => {
  createRoot(element).render(<AccountProfile root={element} />);
});
document.querySelectorAll('[data-react-account-menu]').forEach((element) => {
  createRoot(element).render(<AccountMenu root={element} />);
});
