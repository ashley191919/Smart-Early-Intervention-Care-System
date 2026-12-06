'use strict';
// Selectively adapted from medical-v53. Current pages and dependencies, not its obsolete UI.
const path = require('node:path');
const root = path.resolve(__dirname, '../../EarlyInterventionCare.Api/wwwroot');
const pages = ['staff-login', 'staff-dashboard', 'cases', 'case-detail', 'case-detail-empty', 'case-edit',
  'case-create', 'form-assign', 'response-detail', 'staff-forgot-password', 'staff-reset-password', 'invitation-success'];
const scripts = ['medical-case-create-adapter', 'medical-case-create-api', 'medical-contact-selection', 'medical-contact-records-api', 'medical-contact-records-controller', 'case-create-contacts', 'case-create', 'case-demo-data', 'case-detail', 'case-edit', 'cases', 'form-assign', 'medical-questionnaire-assignment', 'invitation-success',
  'case-assignment-model', 'case-assignment-demo-data', 'case-assignments', 'medical-assessment-assignments', 'medical-assessment-assignments-controller',
  'medical-api', 'medical-case-operation-core', 'medical-appointments', 'medical-appointments-controller', 'medical-follow-up-tasks', 'medical-follow-up-tasks-controller', 'medical-case-status', 'medical-case-status-controller', 'medical-case-detail', 'medical-parent-binding', 'medical-parent-binding-api', 'medical-parent-binding-controller', 'medical-case-edit-api', 'medical-case-edit-controller', 'medical-case-model', 'medical-case-source', 'medical-config', 'medical-demo-client',
  'medical-task-model', 'medical-task-view', 'response-detail', 'medical-parent-result', 'medical-excel-download', 'medical-dashboard-data', 'shared-demo', 'staff-auth', 'staff-dashboard',
  'staff-forgot-password', 'staff-header', 'staff-login', 'staff-login-faq', 'staff-permissions', 'staff-reset-password', 'system-demo-ui'];
const styles = ['auth-common', 'case-create', 'case-detail', 'case-edit', 'cases', 'form-assign', 'invitation-success',
  'response-detail', 'staff-dashboard', 'staff-forgot-password', 'staff-header', 'staff-login-theme', 'staff-login',
  'staff-reset-password', 'system-demo', 'system-interface'];
const assets = Object.freeze([...pages.map(x => x + '.html'), ...scripts.map(x => 'js/' + x + '.js'),
  ...styles.map(x => 'css/' + x + '.css'), 'images/hospital-logo.png'].sort());
module.exports = { root, assets };
