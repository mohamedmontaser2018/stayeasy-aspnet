const api = (path, opts = {}) => {
  const token = localStorage.getItem('stayeasy_token');
  const headers = { 'Content-Type': 'application/json', ...(opts.headers || {}) };
  if (token) headers['Authorization'] = `Bearer ${token}`;
  return fetch(`/api${path}`, { ...opts, headers });
};

const $ = (id) => document.getElementById(id);

function setSession(token, email) {
  if (token) {
    localStorage.setItem('stayeasy_token', token);
    localStorage.setItem('stayeasy_email', email);
  } else {
    localStorage.removeItem('stayeasy_token');
    localStorage.removeItem('stayeasy_email');
  }
  render();
}

function render() {
  const token = localStorage.getItem('stayeasy_token');
  const email = localStorage.getItem('stayeasy_email');
  $('authSection').classList.toggle('hidden', !!token);
  $('appSection').classList.toggle('hidden', !token);
  $('authStatus').textContent = token ? `Logged in as ${email}` : '';
  if (token) {
    loadMyBookings();
  }
}

// --- Tabs ---
$('tabLogin').addEventListener('click', () => {
  $('tabLogin').classList.add('active');
  $('tabRegister').classList.remove('active');
  $('loginForm').classList.remove('hidden');
  $('registerForm').classList.add('hidden');
});
$('tabRegister').addEventListener('click', () => {
  $('tabRegister').classList.add('active');
  $('tabLogin').classList.remove('active');
  $('registerForm').classList.remove('hidden');
  $('loginForm').classList.add('hidden');
});

// --- Auth ---
$('loginForm').addEventListener('submit', async (e) => {
  e.preventDefault();
  $('authError').textContent = '';
  const res = await api('/auth/login', {
    method: 'POST',
    body: JSON.stringify({ email: $('loginEmail').value, password: $('loginPassword').value })
  });
  const data = await res.json();
  if (!res.ok) { $('authError').textContent = data.error || 'Login failed'; return; }
  setSession(data.token, data.email);
});

$('registerForm').addEventListener('submit', async (e) => {
  e.preventDefault();
  $('authError').textContent = '';
  const res = await api('/auth/register', {
    method: 'POST',
    body: JSON.stringify({
      email: $('registerEmail').value,
      password: $('registerPassword').value,
      fullName: $('registerName').value
    })
  });
  const data = await res.json();
  if (!res.ok) { $('authError').textContent = data.error || 'Registration failed'; return; }
  setSession(data.token, data.email);
});

// --- Rooms search ---
$('searchForm').addEventListener('submit', async (e) => {
  e.preventDefault();
  $('bookError').textContent = '';
  const checkIn = $('searchCheckIn').value;
  const checkOut = $('searchCheckOut').value;
  const res = await api(`/rooms/available?checkIn=${checkIn}&checkOut=${checkOut}`);
  const rooms = await res.json();
  const container = $('roomResults');
  container.innerHTML = '';
  if (!res.ok) { $('bookError').textContent = rooms.error || 'Search failed'; return; }
  if (rooms.length === 0) { container.innerHTML = '<p>No rooms available for that range.</p>'; return; }
  for (const room of rooms) {
    const div = document.createElement('div');
    div.className = 'room-item';
    div.innerHTML = `<span>Room ${room.roomNumber} - ${room.roomType} - $${room.nightlyRate}/night</span>`;
    const btn = document.createElement('button');
    btn.textContent = 'Book';
    btn.addEventListener('click', () => bookRoom(room.id, checkIn, checkOut));
    div.appendChild(btn);
    container.appendChild(div);
  }
});

async function bookRoom(roomId, checkIn, checkOut) {
  $('bookError').textContent = '';
  const res = await api('/bookings', {
    method: 'POST',
    body: JSON.stringify({ roomId, checkIn, checkOut })
  });
  const data = await res.json();
  if (!res.ok) { $('bookError').textContent = data.error || 'Booking failed'; return; }
  loadMyBookings();
}

// --- My bookings ---
async function loadMyBookings() {
  const res = await api('/bookings/mine');
  if (!res.ok) return;
  const bookings = await res.json();
  const container = $('myBookings');
  container.innerHTML = '';
  if (bookings.length === 0) { container.innerHTML = '<p>No bookings yet.</p>'; return; }
  for (const b of bookings) {
    const div = document.createElement('div');
    div.className = 'booking-item';
    div.innerHTML = `<span>Room ${b.roomNumber ?? b.roomId} - ${b.checkIn} to ${b.checkOut} - <span class="status-${b.status}">${b.status}</span></span>`;
    if (b.status === 'Confirmed') {
      const btn = document.createElement('button');
      btn.textContent = 'Cancel';
      btn.addEventListener('click', async () => {
        await api(`/bookings/${b.id}/cancel`, { method: 'POST' });
        loadMyBookings();
      });
      div.appendChild(btn);
    }
    container.appendChild(div);
  }
}

$('refreshBookings').addEventListener('click', loadMyBookings);

render();
