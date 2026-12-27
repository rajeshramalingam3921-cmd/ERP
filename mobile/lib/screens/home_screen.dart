import 'package:material_ui/material_ui.dart';

import '../widgets/common.dart';
import 'approvals_screen.dart';
import 'crm_pos_screen.dart';
import 'dashboard_screen.dart';
import 'devices_screen.dart';
import 'notifications_screen.dart';
import 'operations_screen.dart';
import 'security_screen.dart';

class HomeScreen extends StatefulWidget {
  const HomeScreen({super.key});
  @override
  State<HomeScreen> createState() => _HomeScreenState();
}

class _HomeScreenState extends State<HomeScreen> {
  int _tab = 0;
  int _unread = 0;

  @override
  void initState() {
    super.initState();
    _refreshUnread();
  }

  Future<void> _refreshUnread() async {
    try {
      final n = await context.api.unreadCount(context.companyId);
      if (mounted) setState(() => _unread = n);
    } catch (_) {}
  }

  @override
  Widget build(BuildContext context) {
    final s = SessionScope.of(context);
    final company = s.company!;
    final companies = s.me?.companies.length ?? 0;
    return Scaffold(
      appBar: AppBar(
        title: Text(company.name, overflow: TextOverflow.ellipsis),
        actions: [
          PopupMenuButton<String>(
            key: const Key('menu'),
            onSelected: (v) async {
              switch (v) {
                case 'company': s.selectCompany(null);
                case 'devices': await Navigator.of(context).push(MaterialPageRoute(builder: (_) => const DevicesScreen()));
                case 'security': await Navigator.of(context).push(MaterialPageRoute(builder: (_) => const SecurityScreen()));
                case 'signout': await s.signOut();
              }
            },
            itemBuilder: (_) => [
              if (companies > 1) const PopupMenuItem(value: 'company', child: Text('Switch company')),
              const PopupMenuItem(value: 'devices', child: Text('Signed-in devices')),
              const PopupMenuItem(value: 'security', child: Text('Security')),
              const PopupMenuItem(value: 'signout', child: Text('Sign out')),
            ],
          ),
        ],
      ),
      // A key per company so every tab reloads when the company changes.
      body: KeyedSubtree(
        key: ValueKey(company.id),
        child: IndexedStack(index: _tab, children: [
          const DashboardScreen(),
          const ApprovalsScreen(),
          NotificationsScreen(onUnreadChanged: (n) => setState(() => _unread = n)),
          const CrmPosHubScreen(),
          const OperationsHubScreen(),
        ]),
      ),
      bottomNavigationBar: NavigationBar(
        selectedIndex: _tab,
        onDestinationSelected: (i) {
          setState(() => _tab = i);
          if (i == 2) _refreshUnread();
        },
        destinations: [
          const NavigationDestination(icon: Icon(Icons.dashboard_outlined), selectedIcon: Icon(Icons.dashboard), label: 'Dashboard'),
          const NavigationDestination(icon: Icon(Icons.fact_check_outlined), selectedIcon: Icon(Icons.fact_check), label: 'Approvals'),
          NavigationDestination(
            icon: Badge(isLabelVisible: _unread > 0, label: Text('$_unread'), child: const Icon(Icons.notifications_outlined)),
            selectedIcon: const Icon(Icons.notifications),
            label: 'Notifications',
          ),
          const NavigationDestination(icon: Icon(Icons.storefront_outlined), selectedIcon: Icon(Icons.storefront), label: 'CRM & POS'),
          const NavigationDestination(icon: Icon(Icons.factory_outlined), selectedIcon: Icon(Icons.factory), label: 'Operations'),
        ],
      ),
    );
  }
}
